# SPDX-License-Identifier: AGPL-3.0-only
"""Retail cases for the action record builders (runtime/combat/BattleActionRecords.Builders.cs): random step lists of the
retail routines that write the records 800c3fe8, run in the MIPS sandbox from the battle BSS (all zero):
  index    [800c3eac]+2dah = r
  choose   800879a8(slot, target): every kind ffh, actor and target bit
  approach 800819a4(slot) with +2e9 clear and +2e8 the target: the approach record (none for character 4)
  attack   80087af0(slot, strength) with 800c3e18 set (no move): f3h, the attack record, the commit
  ability  8008add0(slot) (Ether / Special Option): kinds ffh, 8008ac88's f3h, the record, the return
  item     8008b908(slot): kinds ffh, f3h, the f5h record, the return
  combo    8008c4a8(slot) (its Deathblow test 8008c81c answering 0): 80087a38, f3h, one record per input byte, the return
  return   80080b64(slot)
Stubbed (they write no record byte; addresses of their stores checked in the disassembly): the calculations 800941a4
(80085ccc's) and 80098c6c (80085c48's), which here write the step's packets (800d2c54 amounts, stride 4; 800d2c88 types);
the camera 800bc404 / 800bcd98 / 8007fce8 / 8007fdec / 80077980 / 8009413c; the driver start 800b89fc and 80080ae4; the
route 800877e0; 80085d34 (text); 8008aa40 (sound); the moves 80087edc / 800881b8; the reaction runner 80079ab0 (answers
0: its rows are 800793f0's, not covered here); the frame wait 800716d8 (+2dbh is set); 8008c81c / 800baf40 / 8008c360 of the
Combo. 80079840, 80085454, 80085618, 80089c08 / 80089c9c run as they are.
Recorded: every record byte, the index, the accumulators 800d2d5c / 800d2d70.
Usage: retail_builder_cases.py OUT.json [count]"""
import json, os, random, struct, sys
HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '../../battlefx/retail'))
from sandbox import Sandbox
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_V0

RECORDS, SIZE, WORK, ACTOR = 0x800c3fe8, 0x900, 0x80188000, 0x80189000
TYPES = [0, 1, 2, 3, 4, 5, 6, 8, 9, 10, 0xff]
ENTITY34 = 0x800ccd1c


def packets(rng):
    return [rng.choice([0, 1, rng.randrange(0x100), rng.randrange(0x10000)]) for _ in range(11)], [rng.choice(TYPES) for _ in range(11)]


def case(box, rng):
    box.reset()
    box.write(0x800c3eac, struct.pack('<I', WORK)); box.write(WORK, bytes(0x300))
    box.write(0x800d2d28, struct.pack('<I', ACTOR)); box.write(ACTOR, bytes(0x200))
    box.w8(WORK + 0x2db, 1)
    flagged = [rng.random() < 0.3 for _ in range(11)]
    for slot in range(11): box.w16(ENTITY34 + slot * 0x170, (0x800 if flagged[slot] else 0) | rng.choice([0, 0, 0x10, 0x8000]))
    characters = [rng.choice([0, 1, 2, 3, 4, 5]) for _ in range(3)]
    for slot in range(3): box.w8(0x800d2d24 + slot, characters[slot])
    queue = []

    def calc(_box):
        amounts, types = queue.pop(0)
        for slot in range(11):
            box.write(0x800d2c54 + 4 * slot, struct.pack('<H', amounts[slot])); box.write(0x800d2c88 + slot, bytes([types[slot]]))

    def ret(value):
        return lambda b: b.cpu.reg_write(UC_MIPS_REG_V0, value)
    stubs = {0x800941a4: calc, 0x80098c6c: calc, 0x80079ab0: ret(0), 0x8008c81c: ret(0)}
    for address in (0x800bc404, 0x800bcd98, 0x8007fce8, 0x8007fdec, 0x80077980, 0x8009413c, 0x800b89fc, 0x80080ae4,
                    0x800877e0, 0x80085d34, 0x8008aa40, 0x80087edc, 0x800881b8, 0x800716d8, 0x800baf40, 0x8008c360):
        stubs.setdefault(address, ret(0))
    steps = []; index = rng.randrange(0, 8)
    box.w8(WORK + 0x2da, index); steps.append(dict(kind='index', record=index))
    for _ in range(rng.randrange(1, 7)):
        kind = rng.choice(['choose', 'approach', 'attack', 'attack', 'ability', 'item', 'combo', 'return'])
        slot = rng.randrange(3); target = rng.choice([rng.randrange(3, 11), rng.randrange(11)])
        mounted = rng.random() < 0.4
        box.w8(0x800d32a1 + slot * 8, 1 if mounted else 0)
        step = dict(kind=kind, slot=slot, target=target, character=characters[slot], mounted=mounted)
        if box.r8(WORK + 0x2da) >= 24: break
        if kind == 'choose':
            state = box.run(0x800879a8, regs={UC_MIPS_REG_A0: slot, UC_MIPS_REG_A1: target}, calls=stubs)
        elif kind == 'approach':
            box.w8(WORK + 0x2e9, 0); box.w8(WORK + 0x2e8, target)
            state = box.run(0x800819a4, regs={UC_MIPS_REG_A0: slot}, calls=stubs)
        elif kind == 'attack':
            box.w8(0x800c3e18, 1); box.w8(WORK + slot * 0x40 + 0x3c, target)
            box.w8(WORK + 0x2dc, rng.randrange(0, 8)); strength = rng.randrange(1, 4)
            queue.append(packets(rng)); step.update(amounts=queue[-1][0], types=queue[-1][1], flagged=flagged[target])
            state = box.run(0x80087af0, regs={UC_MIPS_REG_A0: slot, UC_MIPS_REG_A1: strength}, calls=stubs)
            step['record'] = (box.r8(WORK + 0x2dc) - 1) & 0xffff
        elif kind in ('ability', 'item'):
            ability = rng.randrange(0, 16); box.w8(WORK + 0x2e6, ability); box.w8(0x800c3e2c, target)
            box.w16(0x800c3d64, rng.randrange(0x10000) & 0x7ff)
            descriptor = rng.choice([0, 1, 2, 4])
            if kind == 'ability':
                box.w16(0x800cdd40 + (ability + 0x16) * 0x28 + slot * 0x5f0, descriptor)
                box.w16(0x800cef10 + (ability + 0x15) * 0x28 + slot * 0x690, descriptor)
            else:
                box.w16(0x800d2204 + ability * 16, descriptor); word = rng.randrange(0x10000); box.w16(0x800d2c98, word); step['word'] = word
            queue.append(packets(rng)); step.update(amounts=queue[-1][0], types=queue[-1][1])
            state = box.run(0x8008add0 if kind == 'ability' else 0x8008b908, regs={UC_MIPS_REG_A0: slot}, calls=stubs)
            mask = box.r16(0x800d2c94); step['mask'] = mask
            step['flagged_enemies'] = sum(1 << s for s in range(3, 11) if mask & 0xfff8 & (1 << s) and flagged[s])
            if kind == 'ability': step['record'] = (box.r8(WORK + 0x2dc) - 1) & 0xffff
        elif kind == 'combo':
            box.w8(0x800c3e2c, target)
            inputs = [rng.choice([0, 1, 2, 3, 4, 5, 6, 0xff]) for _ in range(7)]
            if rng.random() < 0.5:
                cut = rng.randrange(1, 7); inputs[cut:] = [0xff] * (7 - cut)
            box.write(WORK + 0x2c4, bytes(inputs))
            lists = [packets(rng) for i in inputs if i != 0xff]
            if box.r8(WORK + 0x2da) + 1 + len(lists) >= 30: continue
            queue.extend(lists)
            step.update(inputs=inputs, flagged=flagged[target], packets=[dict(amounts=a, types=t) for a, t in lists])
            state = box.run(0x8008c4a8, regs={UC_MIPS_REG_A0: slot}, calls=stubs)
        else:
            state = box.run(0x80080b64, regs={UC_MIPS_REG_A0: slot}, calls=stubs)
        if state['error'] or not state['returned'] or queue: return None
        steps.append(step)
    return dict(steps=steps, records=box.read(RECORDS, SIZE).hex(), index=box.r8(WORK + 0x2da),
                accumulated_types=box.read(0x800d2d5c, 11).hex(), accumulated_amounts=box.read(0x800d2d70, 22).hex())


def main():
    out = sys.argv[1]; count = int(sys.argv[2]) if len(sys.argv) > 2 else 500
    rng = random.Random(17); box = Sandbox(); cases = []; refused = 0; kinds = {}
    while len(cases) < count:
        c = case(box, rng)
        if c is None:
            refused += 1
            if refused > 20 * count: raise SystemExit(f'refused {refused} cases')
            continue
        cases.append(c)
        for s in c['steps']: kinds[s['kind']] = kinds.get(s['kind'], 0) + 1
    json.dump(cases, open(out, 'w'))
    print(f'{len(cases)} builder cases, refused {refused}, steps {kinds}')


if __name__ == '__main__': main()
