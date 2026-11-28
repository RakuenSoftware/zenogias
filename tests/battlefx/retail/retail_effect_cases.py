# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the battle effect VM handlers: one instruction of the battle step 800c11cc in the MIPS sandbox on
random task records, recorded before/after (task record bytes, cursor advance, kernel random value).
Usage: retail_effect_cases.py OUT.json [opcodes...]"""
import json, random, struct, sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_V0

TASK, BANK, OBJECT = 0x80180000, 0x80190000, 0x801a0000
STEP, HEAD = 0x800c11cc, 0x800c11f4
SIZE = 0xb4
# Pointer fields: object +20, sets +24/+44/+48/+4c, view table +54, header +58, alias table +60, cursor +64, callback +68,
# children +6c, parent +70, target +74, travel +7c, window +88, sound set +50.
POINTERS = (0x20, 0x24, 0x44, 0x48, 0x4c, 0x50, 0x54, 0x58, 0x60, 0x64, 0x68, 0x6c, 0x70, 0x74, 0x7c, 0x88)
AT, WINDOW, VIEW, ALIASES = 0x800, 0x400, 0x200, 0x300
# Subs reading a record at operand + s16 (the offset is kept inside the random bank).
RECORD_SUBS = {0xf9: (0x5b, 0x5c, 0x5d, 0x5e)}


def case(box, rng, code, step=STEP, head=HEAD, setup=None, prepare=None, finish=None, calls=None):
    record = bytearray(rng.randrange(256) for _ in range(SIZE))
    for p in POINTERS: struct.pack_into('<I', record, p, 0)
    struct.pack_into('<h', record, 0x9e, 0)                       # the step runs
    record[0x8c] = rng.choice([0x10, 0x0c, 0x08, 0x04])          # a sane local stack byte
    struct.pack_into('<I', record, 0xa8, struct.unpack_from('<I', record, 0xa8)[0] & ~1)   # not travelling
    struct.pack_into('<I', record, 0xac, (struct.unpack_from('<I', record, 0xac)[0] & ~(0xfff << 7)) | (rng.choice([0x100, 0x80, 0x200, 0x155]) << 7))
    record[0xb0] = 0xff; record[0xaf] = rng.randrange(0x3f)
    struct.pack_into('<I', record, 0x3c, (struct.unpack_from('<I', record, 0x3c)[0] & ~3) | 1)
    struct.pack_into('<I', record, 0x40, struct.unpack_from('<I', record, 0x40)[0] & ~(0xf << 13))
    bank = bytearray(rng.randrange(256) for _ in range(0x1000))
    bank[AT:AT + len(code)] = code
    if code[0] in (0xe5, 0xfa, 0xe8, 0xc8, 0xdf):   # a local operand inside the 16 locals, or a window byte
        sp = record[0x8c]; selector = rng.choice([rng.randrange(-sp, 16 - sp) & 0xff, 0x80 | rng.randrange(0x40)])
        bank[AT + (2 if code[0] in (0xe8, 0xc8) else 1)] = selector
    if code[0] == 0xd0:                       # two local operands (80020d68: 8001fba4 on each)
        sp = record[0x8c]
        for k in (1, 2): bank[AT + k] = rng.choice([rng.randrange(-sp, 16 - sp) & 0xff, 0x80 | rng.randrange(0x40)])
    if code[0] == 0x85:                       # a return address an e2 pushed (low 24 bits of a pointer into the bank)
        record[0x8c] = min(record[0x8c], 0x0c); sp = record[0x8c]; target = (BANK + 0x900) & 0xffffff
        record[0x8e + sp:0x8e + sp + 3] = bytes([target & 0xff, (target >> 8) & 0xff, target >> 16])
    if prepare: prepare(record, bank, rng)
    box.reset()
    full = bytearray(record); struct.pack_into('<I', full, 0x64, BANK + AT); struct.pack_into('<I', full, 0x88, BANK + WINDOW)
    struct.pack_into('<I', full, 0x20, OBJECT); struct.pack_into('<I', full, 0x54, BANK + VIEW); struct.pack_into('<I', full, 0x60, BANK + ALIASES)
    box.write(TASK, full); box.write(BANK, bank); box.write(OBJECT, bytes(0x54))
    if setup: setup(box)
    value = rng.randrange(0x8000)
    def rand(b): b.cpu.reg_write(UC_MIPS_REG_V0, value)
    state = box.run(step, stop=lambda pc, n: pc == head and n >= 2, regs={UC_MIPS_REG_A0: TASK}, limit=200000, calls={0x8003fa38: rand, **(calls or {})})
    after = bytearray(box.read(TASK, SIZE)); cursor = struct.unpack_from('<I', after, 0x64)[0]
    for p in POINTERS: struct.pack_into('<I', after, p, 0)
    object_after = box.read(OBJECT, 0x54).hex()
    more = finish(box) if finish else {}
    return dict(**more, object_after=object_after, record=record.hex(), bank=bank.hex(), at=AT, window=WINDOW, view=VIEW, aliases=ALIASES, base=BANK & 0xffffff, random=value, error=state['error'],
                after=after.hex(), cursor=(cursor - BANK) if cursor else -1, global_pause=box.r32(0x80059428), signal=box.r8(0x800c3624))


def main():
    out = sys.argv[1]; ops = [int(x[:2], 16) for x in sys.argv[2:]]; subs = {int(x[:2], 16): [] for x in sys.argv[2:] if len(x) == 4}
    for x in sys.argv[2:]:
        if len(x) == 4: subs[int(x[:2], 16)].append(int(x[2:], 16))
    ops = list(dict.fromkeys(ops))
    rng = random.Random(7); box = Sandbox(); cases = []
    for op in ops:
        for k in range(12):
            operands = bytes(rng.randrange(256) for _ in range(3))
            if op in (0xb8,): operands = bytes([rng.choice([1, 2, 3, 0xff, 0xfe])]) + operands[1:]
            if op in subs: operands = bytes([rng.choice(subs[op])]) + operands[1:]
            if op in subs and operands[0] in RECORD_SUBS.get(op, ()):   # a record at operand + s16 inside the bank
                offset = rng.randrange(-0x700, 0x700) & 0xffff; operands = bytes([operands[0], offset & 0xff, offset >> 8])
            if op == 0xc8: operands = bytes([rng.choice([0xa0, 0xa5, 0xbb, 0xb5, 0xbf, 0xb4, 0xa7, 0xac, 0xad])]) + operands[1:]
            cases.append(dict(op=op, **case(box, rng, bytes([op]) + operands)))
    for op in (0x00, 0x05, 0x13, 0x2f, 0x3a):
        for k in range(6): cases.append(dict(op=op, **case(box, rng, bytes([op, 0, 0, 0]))))
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} cases, errors {sum(1 for c in cases if c["error"])}')


if __name__ == '__main__': main()
