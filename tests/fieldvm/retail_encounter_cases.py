# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field's random encounters (FieldEncounters, FieldInterpreter.Encounters.cs).

Runs a7 (8009f5f4, which calls 80079288 while a direction is held) and f7 (8008e85c -> 8008e718) in the actor
sandbox of retail_actor_cases.py with 80079288 and the kernel generator 8003fa38 running live. The battle preloads
800199cc and 80281204 are stubbed and recorded. Written before, read back after: the gates (800adbdc, 800adbe4,
800adbec, 8004f308, 800adb2c, byte 800adb04), the timers (800b2294 countdown, 800b2298 period, 800b229c count,
800b22a0 x32), the music table 800b2270 and 800b2290, the weights 80065adc, 80059508 / 800594f8, 800adbd0 and the
seed 8005a1fc.

usage: retail_encounter_cases.py disc1.bin out.json [cases per opcode]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base
import retail_actor_cases as actors

GATES = [(0x800adbdc, 'i'), (0x800adbe4, 'i'), (0x800adbec, 'i'), (0x8004f308, 'i'), (0x800adb2c, 'i'), (0x800adb04, 'B')]
COUNTDOWN, PERIOD, COUNT, TIMERS, MUSIC, BATTLE_MUSIC, WEIGHTS = 0x800b2294, 0x800b2298, 0x800b229c, 0x800b22a0, 0x800b2270, 0x800b2290, 0x80065adc
FORMATION, KIND, REQUESTED, SEED, NO_MODULE, PRELOADED = 0x80059508, 0x800594f8, 0x800adbd0, 0x8005a1fc, 0x8004f370, 0x800c268c
EXTRA = {0x800199cc: 'module', 0x80281204: 'preload'}


class EncounterSandbox(actors.ActorSandbox):
    live = frozenset([0x80079288])

    def __init__(self, image):
        super().__init__(image)
        actors.STUBS.update(EXTRA)
        for address in EXTRA: self.cpu.hook_add(UC_HOOK_CODE, self.stub, begin=address, end=address, user_data=address)

    def prepare(self, case):
        e = case['encounter']
        for (address, kind), value in zip(GATES, e['gates']): self.w(address, struct.pack('<' + kind, value))
        self.w(COUNTDOWN, struct.pack('<iii', e['countdown'], e['period'], e['count']))
        self.w(TIMERS, struct.pack('<32H', *e['timers'])); self.w(MUSIC, struct.pack('<16H', *e['music'])); self.w(BATTLE_MUSIC, struct.pack('<H', e['battle_music']))
        self.w(WEIGHTS, bytes(e['weights'])); self.w(FORMATION, bytes([0xff])); self.w(KIND, bytes([0x5a])); self.w(REQUESTED, struct.pack('<I', 0))
        self.w(SEED, struct.pack('<I', e['seed'])); self.w(NO_MODULE, struct.pack('<I', e['no_module'])); self.w(PRELOADED, struct.pack('<I', e['preloaded']))

    def collect(self, case, after):
        after['encounter'] = dict(countdown=struct.unpack('<i', self.r(COUNTDOWN, 4))[0], period=struct.unpack('<i', self.r(PERIOD, 4))[0], count=struct.unpack('<i', self.r(COUNT, 4))[0],
                                  timers=list(struct.unpack('<32H', self.r(TIMERS, 64))), battle_music=struct.unpack('<H', self.r(BATTLE_MUSIC, 2))[0],
                                  formation=self.r(FORMATION, 1)[0], kind=self.r(KIND, 1)[0], requested=struct.unpack('<I', self.r(REQUESTED, 4))[0],
                                  running=struct.unpack('<i', self.r(0x800adbdc, 4))[0], seed=struct.unpack('<I', self.r(SEED, 4))[0])


def encounter_state(rng):
    period = rng.choice([0, 1, 2, 3, 5, 30, 100, 0x200, 0x7fff])
    count = rng.choice([0, 1, 2, 3, 5, 16, 32]) if period else rng.choice([0, 1, 3])
    count = min(count, period + 1) if period else count
    def timer(): return rng.choice([0xffff, 0xffff, 0, 1, 1, 1, 1, 2, 3, rng.randrange(0x10000)])
    weights = [rng.choice([0, 0, 1, 5, 64, 255]) for _ in range(16)]
    if rng.random() < 0.1: weights = [0] * 16
    gates = [rng.choice([-1, -1, -1, -1, 0, 1]), rng.choice([-1, -1, -1, -1, 0]), rng.choice([-1, -1, -1, -1, 0]), rng.choice([0, 0, 0, 0, -1, 5]),
             rng.choice([0, 0, 0, 0, 1, 2]), rng.choice([1, 1, 1, 1, 0, 3])]
    if rng.random() < 0.7: gates = [-1, -1, -1, 0, 0, 1]
    if period == 0 and rng.random() < 0.8: period = rng.choice([1, 5, 30, 0x200]); count = min(rng.choice([1, 2, 5]), period + 1)
    return dict(gates=gates, countdown=rng.choice([1, 1, 2, 3, 0, -1, 10]), period=period, count=count, timers=[timer() for _ in range(32)],
                music=[rng.choice([0x1d, 0x1d, rng.randrange(0x10000)]) for _ in range(16)], battle_music=rng.randrange(0x10000), weights=weights,
                seed=rng.randrange(1 << 32), no_module=rng.choice([0, 0, 1]), preloaded=rng.choice([0, 0, 1]))


def f7(rng, case):
    """f7 period count: literals, or variables the case sets to a value the refill can finish with."""
    period = rng.choice([0, 1, 2, 5, 30, 100, 0x200, 0x7fff]); count = rng.choice([0, 1, 2, 5, 16, 32, 33, 40, 0x7fff])
    if count > 0 and period + 1 < min(count, 32): period = min(count, 32) + rng.randrange(3)
    vars = bytearray.fromhex(case['vars']); words = []
    for value in (period, count):
        if rng.random() < 0.7: words.append(0x8000 | value)
        else:
            variable = rng.randrange(0, 0x400, 2); struct.pack_into('<H', vars, variable, value); words.append(variable)
    if words[1] < 0x8000 and words[0] == words[1]: words[1] = 0x8000 | count  # same variable for both
    case['vars'] = vars.hex()
    return bytes([0xf7]) + struct.pack('<2H', *words)


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 500
    box = EncounterSandbox(image); rng = random.Random(20261113); cases = []
    for op in (0xa7, 0xf7):
        for _ in range(per):
            entities = [base.random_entity(rng) for _ in range(actors.ACTOR_COUNT)]
            entities[0]['flags0'] |= 0x4000
            if rng.random() < 0.1: entities[0]['flags0'] &= ~0x4000
            case = dict(code=b''.hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(),
                        entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(actors.ACTOR_COUNT)],
                        party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)], characters=[0, 1, 2], ended=rng.randrange(2),
                        gears=0, controlled=0, change=0, idle_marks=0, held=0 if rng.random() < 0.95 else 1, field=rng.randrange(0x10000),
                        windows=[(0, 0, 0)] * 4, pad=(rng.choice([1, 2, 4, 8, 3, 9]) << 12) | rng.randrange(0x1000) if rng.random() < 0.9 else rng.randrange(0x1000),
                        alternate=0, view_heading=rng.randrange(-0x800, 0x1000), dialogues=[1, 1, 1, 1], in_gear=[0, 0, 0],
                        vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=entities, actors=[actors.actor_words(rng) for _ in range(actors.ACTOR_COUNT)],
                        encounter=encounter_state(rng))
            case['code'] = (bytes([0xa7]) if op == 0xa7 else f7(rng, case)).hex()
            case['after'] = box.run_case(case)
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    started = sum(1 for case in cases if case['after']['encounter']['requested'])
    print(f'{len(cases)} retail encounter cases (a7, f7); {started} start a battle')


if __name__ == '__main__':
    main()
