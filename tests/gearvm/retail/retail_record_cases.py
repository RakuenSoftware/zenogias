# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the action records 800c3fe8 (runtime/combat/BattleActionRecords.cs): random step lists of the
accumulator reset 80085350, the record clear 80085388 (record [800c3eac]+2dah) and the commit's record write 80085454(r)
(packets 800d2c54 amounts, stride 4, and 800d2c88 types), run in the MIPS sandbox from the battle BSS (all zero). Recorded:
the 900h record bytes and the accumulators 800d2d5c (types) / 800d2d70 (amounts) after the steps.
Usage: retail_record_cases.py OUT.json [count]"""
import json, os, random, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '../../battlefx/retail'))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0

RECORDS, SIZE, WORK = 0x800c3fe8, 0x900, 0x80188000
TYPES = [0, 1, 2, 3, 4, 5, 6, 8, 9, 10, 0xff]


def case(box, rng):
    box.reset()
    box.write(0x800c3eac, struct.pack('<I', WORK)); box.write(WORK, bytes(0x300))
    steps = []
    for _ in range(rng.randrange(1, 12)):
        kind = rng.choice(['reset', 'clear', 'commit', 'commit', 'commit'])
        record = rng.choice([0, 0, 1, 2, rng.randrange(32)])
        step = dict(kind=kind, record=record)
        if kind == 'reset':
            state = box.run(0x80085350)
        elif kind == 'clear':
            box.write(WORK + 0x2da, bytes([record])); state = box.run(0x80085388)
        else:
            amounts = [rng.choice([0, 1, rng.randrange(0x100), rng.randrange(0x10000)]) for _ in range(11)]
            types = [rng.choice(TYPES) for _ in range(11)]
            for slot in range(11):
                box.write(0x800d2c54 + 4 * slot, struct.pack('<H', amounts[slot]))
                box.write(0x800d2c88 + slot, bytes([types[slot]]))
            state = box.run(0x80085454, regs={UC_MIPS_REG_A0: record})
            step.update(amounts=amounts, types=types)
        if state['error'] or not state['returned']: return None
        steps.append(step)
    return dict(steps=steps, records=box.read(RECORDS, SIZE).hex(), accumulated_types=box.read(0x800d2d5c, 11).hex(),
                accumulated_amounts=box.read(0x800d2d70, 22).hex())


def main():
    out = sys.argv[1]; count = int(sys.argv[2]) if len(sys.argv) > 2 else 500
    rng = random.Random(13); box = Sandbox(); cases = []; refused = 0
    while len(cases) < count:
        c = case(box, rng)
        if c is None: refused += 1; continue
        cases.append(c)
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} record cases, refused {refused}')


if __name__ == '__main__': main()
