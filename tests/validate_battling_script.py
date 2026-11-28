# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle of the Battling script machine 8007107c (tutorial lessons and the scripted event).

The machine of validate_battling_match.py (kernel + Battling program, two real Gears set up and a round initialised by
80079b44) runs 8007107c directly. Each case writes a random script of the machine's own opcodes (every entry of its
table 8006fb0c except 10 / 11, which jump back to the fetch forever) at 80090f38 (the program's script area; the C#
contract writes the same bytes into its program image), randomises the fighters' positions, HP and heat, the
distance word 8009284c, the bearing 80092934 and the machine's globals (pc 800925f8, counter 800925fc, actor 80092894,
message 800925d4, window goal 800925e8 / 800925ec, heat pin 80092600), then runs 1..8 steps. The kernel window is
modelled at its interface: 80033cd0 returns the case's stop reason until 800345e0 (confirm) is called; 800346d4 (the
lesson list's close), 80083c0c (program state requests) and the sound stops 80039c4c / 80039ff8 are recorded. After
every step the whole match state of the lockstep oracle and the machine's globals are kept.

--export-cases writes them; XenoDomainContracts --battling-script-cases=<json> --discs=<disc copy> replays them on
BattlingScript.
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import validate_battling_math as base
import validate_battling_match as match
from oracle.battling import DATA_DIRECTORY, GEAR_COUNT, RULES_FILE_ID, battling_file, gear_class_bits, gear_model_file
from oracle.xenogears_disc import XenogearsDisc, unpack

STEP, SCRIPT, SCRIPT_SIZE = 0x8007107c, 0x80090f38, 0x124
PC, COUNTER, ACTOR, MESSAGE, GOAL_X, GOAL_Y, CURRENT_X, CURRENT_Y, MOVING, CAMERA_MODE, EVENT, PIN = (
    0x800925f8, 0x800925fc, 0x80092894, 0x800925d4, 0x800925e8, 0x800925ec, 0x800925e0, 0x800925e4, 0x800925f0, 0x80092904, 0x80092900, 0x80092600)
WINDOW_STATE, CONFIRM, LIST_CLOSE, PROGRAM_STATE, MUSIC_STOP, EFFECTS_STOP = 0x80033cd0, 0x800345e0, 0x800346d4, 0x80083c0c, 0x80039c4c, 0x80039ff8
# Opcode -> operand count (8006fb0c; 10 and 11 left out).
OPERANDS = {0x00: 0, 0x01: 1, 0x02: 0, 0x03: 0, 0x04: 0, 0x05: 0, 0x06: 0, 0x07: 0, 0x08: 0, 0x09: 0, 0x0a: 0, 0x0b: 0, 0x0c: 0, 0x0d: 0,
            0x0e: 1, 0x0f: 1, 0x12: 1, 0x13: 0, 0x14: 1, 0x15: 2, 0x16: 1, 0x17: 1, 0x18: 1, 0x19: 0, 0x1a: 0, 0x1b: 0, 0x1c: 1, 0x1d: 1,
            0x1e: 0, 0x1f: 1, 0x20: 1, 0x21: 1, 0x22: 1}


def operand(generator, op):
    if op in (0x01, 0x0e, 0x0f, 0x14):
        return [generator.randint(1, 4)]
    if op == 0x16:
        return [generator.randrange(5)]
    if op == 0x21:
        return [generator.randrange(6)]
    if op in (0x1c, 0x1d, 0x22):
        return [generator.choice((0, 1, generator.randrange(256)))]
    if op == 0x15:
        return [generator.randrange(256), generator.randrange(256)]
    return [generator.randrange(256) for _ in range(OPERANDS[op])]


def script(generator):
    data = []
    ops = [op for op in OPERANDS if op != 0x00]
    while len(data) < 40:
        op = generator.choice(ops)
        data += [op] + operand(generator, op)
    data += [0x00]
    return data


class Kernel:
    """The kernel window and the calls the machine makes outside the rules, at their interface."""

    def __init__(self, machine):
        self.machine, self.stop, self.calls = machine, 0, []
        cpu = machine.cpu
        for address in (WINDOW_STATE, CONFIRM, LIST_CLOSE, PROGRAM_STATE, MUSIC_STOP, EFFECTS_STOP):
            cpu.hook_add(UC_HOOK_CODE, self._hook, begin=address, end=address)

    def _hook(self, cpu, address, size, user):
        value = 0
        if address == WINDOW_STATE:
            value = self.stop
        else:
            if address == CONFIRM:
                self.stop = 0
            self.calls.append([address, cpu.reg_read(UC_MIPS_REG_A0)])
        cpu.reg_write(UC_MIPS_REG_V0, value)
        cpu.reg_write(UC_MIPS_REG_PC, cpu.reg_read(UC_MIPS_REG_RA))


def globals_of(machine):
    peek = machine.peek
    actor = peek(ACTOR, 'I')[0]
    return dict(pc=peek(PC, 'I')[0], counter=peek(COUNTER, 'i')[0], actor=0 if actor == match.RECORDS[0] else 1 if actor == match.RECORDS[1] else -1,
                message=peek(MESSAGE, 'i')[0], goal_x=peek(GOAL_X, 'i')[0], goal_y=peek(GOAL_Y, 'i')[0], current_x=peek(CURRENT_X, 'i')[0],
                current_y=peek(CURRENT_Y, 'i')[0], moving=peek(MOVING, 'B')[0], camera_mode=peek(CAMERA_MODE, 'i')[0], event=peek(EVENT, 'i')[0],
                pin=peek(PIN, 'h')[0])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--export-cases', type=Path, required=True)
    parser.add_argument('--cases', type=int, default=200)
    parser.add_argument('--seed', type=int, default=0x5c1)
    args = parser.parse_args()
    generator = random.Random(args.seed)
    with XenogearsDisc(args.disc) as disc:
        executable, overlay = disc.executable(), unpack(disc.file(35))
        rules = unpack(battling_file(disc, DATA_DIRECTORY, RULES_FILE_ID))
        terrain_file = unpack(disc.file(48))
        gear_files = {gear: unpack(gear_model_file(disc, gear)) for gear in (0, 5, 17, 28)}
    class_bits = gear_class_bits(overlay)
    machine, models, pair, cases, names, executed = None, None, None, [], None, set()
    for index in range(args.cases):
        if index % 25 == 0:
            pair = ((0, 5), (0, 28), (0, 17), (5, 0))[index // 25 % 4]
            machine = match.Machine(executable, overlay, rules, terrain_file)
            machine.rules_header = rules
            models = [machine.gear(player, gear, gear_files[gear], class_bits[gear]) for player, gear in ((0, pair[0]), (1, pair[1]))]
            kernel = Kernel(machine)
            machine.cpu.hook_add(UC_HOOK_CODE, lambda cpu, address, size, user: executed.add(address), begin=STEP, end=0x80071724)
        machine.poke(0x800928c8, 'i', 5)
        machine.poke(0x80092790, 'i', 7)
        machine.poke(0x8009292c, 'i', 0x100)
        machine.poke(0x80099d9d, '3B', 0, 0, 0)
        machine.call(match.ROUND_INIT)
        for player in range(2):
            record = match.RECORDS[player]
            machine.poke(record, '3i', generator.randrange(0x1000, 0x7000), generator.randrange(-0x400, 0x100), generator.randrange(0x1000, 0x7000))
            machine.poke(record + 0xb4, 'h', generator.randrange(1, 301))
            machine.poke(record + 0xb6, 'h', generator.randrange(0x1001))
            machine.poke(record + 0xd0, 'I', machine.peek(record + 0xd0, 'I')[0] | generator.choice((0, 0x8000, 0x3a)))
        machine.poke(0x8009284c, 'i', generator.choice((generator.randrange(0x1000), 0x100, 0x400, 0x800, 0x401, 0xff)))
        machine.poke(0x80092934, 'i', generator.randrange(0x1000))
        data = script(generator)
        machine.poke(SCRIPT, f'{SCRIPT_SIZE}B', *(data + [0] * (SCRIPT_SIZE - len(data))))
        machine.poke(PC, 'I', SCRIPT)
        machine.poke(COUNTER, 'i', generator.choice((0, 0, generator.randint(1, 3))))
        machine.poke(ACTOR, 'I', match.RECORDS[generator.randrange(2)])
        machine.poke(MESSAGE, 'i', generator.randrange(0x50))
        machine.poke(GOAL_X, '2i', generator.randrange(0x140), generator.randrange(0xda))
        machine.poke(CURRENT_X, '2i', 0xa0, 0x6d)
        machine.poke(MOVING, 'B', generator.randrange(2))
        machine.poke(CAMERA_MODE, '2i', 0, 0)
        machine.poke(EVENT, 'i', 0)
        machine.poke(PIN, 'h', generator.choice((0, 0, generator.randrange(0x101) << 4)))
        state = match.State(machine, models, None)
        names = state.names
        before, vm = state.read(), globals_of(machine)
        steps = []
        for step in range(generator.randint(1, 8)):
            kernel.stop, kernel.calls = generator.choice((0, 0, 1, 2, 3, 4)), []
            stop = kernel.stop
            pressed = generator.choice((0, 0x20))
            machine.poke(0x8005948c, 'H', pressed)
            machine.call(STEP)
            steps.append(dict(stop=stop, pressed=pressed, calls=kernel.calls, globals=globals_of(machine), state=state.read()))
        cases.append(dict(gears=list(pair), names=names, script=data, before=before, vm=vm, steps=steps))
    args.export_cases.write_text(json.dumps(dict(schema=1, terrain=list(struct.unpack_from('<16384I', terrain_file, 0)), cases=cases), separators=(',', ':')) + '\n')
    ops = {}
    for case in cases:
        at = 0
        while at < len(case['script']):
            op = case['script'][at]
            ops[op] = ops.get(op, 0) + 1
            at += 1 + OPERANDS[op]
    print(f'BATTLING_SCRIPT_CASES cases={len(cases)} steps={sum(len(case["steps"]) for case in cases)} opcodes={len(ops)} '
          f'machine_instructions={len(executed)}')


if __name__ == '__main__':
    main()
