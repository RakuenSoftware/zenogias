# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle of the Battling program's own menu (runtime/battling/BattlingMenu.cs).

The Battling program (kernel module 4, unpacked at 8006faf0) runs in Unicorn beside the boot executable; the kernel's
SquareRoot0 (80048c4c..80048e94) runs its COP2 instructions on the one GTE model (tests/psx_gte.py). The menu layout
800814ac runs first (its help-line windows 80080f04 stubbed), then a scenario starts the menu the way the program does:
  * open    the program's own menu: 8007eee8 (Gear list, launch byte 1, a random progress word 8006ef64) and 800809d8;
  * bout    the fight's pause 80080c48(1);
  * practice the practice pause 80080c48(2);
  * options the bout pause, then 80080964(1): the options record, which no item of this build names;
and the state handler 80081d2c runs frame by frame on random pad words (held 80059570/4, repeat 800594a4/8, pressed
8005948c/90, sticks 80059430..3c, pad types through 80035734, the vertical-blank word 80059488), until the program
leaves the menu (no record, a start request 80092924, the tutorial, the exit). Presentation calls are stubbed and
recorded in call order: sounds 8008eb4c, Gear files 8008509c / 80085134, the help line 80081094, the backdrop
80080ae8 / capture 80080b58, stop-all 80039ff8, the versus screen 8007f258, the tutorial 800719f0, the program state
80083c0c (its word 80092794 set), the Gear pictures (80080780's first upload); the exit 800851d4 runs its option save
80088a40 with the kernel calls stubbed. Every glyph the printer 8007e964 puts down is recorded with the cursor and the
colour bytes. After each frame every global the menu writes is read back.

The cases go to --export-cases; XenoDomainContracts --battling-menu-cases=<json> --discs=<disc copy> replays them.
"""
import argparse
import json
import random
import struct
import sys
from pathlib import Path

from unicorn import UC_ARCH_MIPS, UC_HOOK_CODE, UC_MODE_LITTLE_ENDIAN, UC_MODE_MIPS32, Uc
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_PC, UC_MIPS_REG_RA, UC_MIPS_REG_S0, UC_MIPS_REG_SP, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parent))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from psx_gte import Gte
from oracle.battling import DATA_DIRECTORY, RULES_FILE_ID, battling_file
from oracle.xenogears_disc import XenogearsDisc, unpack

BASE = 0x8006faf0
P = 0x1fffffff
RETURN, STACK = 0x801ff000, 0x801fe000
RECORDS, RECORD_SIZE = 0x800915ac, 60
ITEMS_FIRST, ITEMS_END = 0x80091368, 0x800915ac
GLYPH_BUFFER, SCRATCH, RULES = 0x80180000, 0x80190000, 0x801a0000
STUBS = {0x80036420: 'pad', 0x80035734: 'type', 0x8008eb4c: 'sound', 0x80080ae8: 'backdrop', 0x80080b58: 'capture', 0x80039ff8: 'stop',
         0x8008509c: 'load', 0x80085134: 'release', 0x80081094: 'help', 0x80044894: None, 0x8007f258: 'versus', 0x800719f0: 'tutorial',
         0x80083c0c: 'state', 0x80028a60: None, 0x800320e8: None, 0x800891c0: None, 0x80080f04: None, 0x80031bdc: None,
         0x8003852c: None, 0x80039c4c: None, 0x800399d4: None, 0x8001996c: None, 0x800445d0: None, 0x8004b54c: None, 0x80019acc: None}
BYTES = {'level': 0x80099d98, 'frame_rate': 0x80099d9a, 'first_vibration': 0x80099d9b, 'second_vibration': 0x80099d9c,
         'first_computer': 0x80099d9d, 'second_computer': 0x80099d9e, 'rounds': 0x80099d9f, 'motion_option': 0x80099da1,
         'practice': 0x80099da2, 'tether': 0x80092884, 'reader': 0x800928fc, 'notice': 0x80092764, 'backdrop': 0x80092758,
         'capture': 0x8009275c, 'fade': 0x800926fc, 'first_help': 0x8009273c, 'second_help': 0x80092740, 'launch': 0x8005061c}
WORDS = {'game_kind': 0x800928c8, 'start': 0x80092924, 'program_state': 0x80092794, 'pictures_loaded': 0x80092940, 'chosen': 0x80092710,
         'first_cursor': 0x80092700, 'second_cursor': 0x80092704, 'second_active': 0x80092754, 'start_first': 0x80092714,
         'start_second': 0x80092720, 'pending_help': 0x80092744, 'first_on_gear': 0x8009272c, 'second_on_gear': 0x80092730,
         'rounds_started': 0x80092950, 'continued': 0x800912f0, 'motion_speed': 0x8009292c, 'port': 0x80091364,
         'option_word': 0x8006f980, 'first_marks': 0x80098800, 'second_marks': 0x800970e4}
HALVES = {'motion_speed_half': 0x80099da4, 'first_gear': 0x80098035, 'second_gear': 0x80097919}
PAD_BITS = (0x1000, 0x4000, 0x2000, 0x8000, 0x20, 0x40, 0x10, 0x80, 0x1, 0x800, 0x8, 0x4)


class Menu:
    def __init__(self, executable, program, rules):
        load, size = struct.unpack_from('<II', executable, 24)
        self.cpu = cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000)
        cpu.mem_write(load & P, executable[2048:2048 + size])
        cpu.mem_write(BASE & P, program)
        self.gte = Gte()
        self.gte.patch(cpu, 0x80048c4c, 0x80048e94)
        cpu.hook_add(UC_HOOK_CODE, lambda c, a, s, u: self.gte.step(c, a), begin=0x80048c4c, end=0x80048e94)
        for address in STUBS:
            cpu.hook_add(UC_HOOK_CODE, self._stub, begin=address, end=address)
        cpu.hook_add(UC_HOOK_CODE, self._glyph, begin=0x8007e964, end=0x8007e964)
        cpu.hook_add(UC_HOOK_CODE, self._pictures, begin=0x800807a8, end=0x800807a8)
        cpu.hook_add(UC_HOOK_CODE, self._exit, begin=0x800851d4, end=0x800851d4)
        cpu.hook_add(UC_HOOK_CODE, self._marks, begin=0x8007f880, end=0x8007f880)
        cpu.hook_add(UC_HOOK_CODE, self._pause, begin=0x80080c48, end=0x80080c48)
        self.paused = None
        self.poke(RULES, f'{len(rules)}s', rules)
        count, first, second, end = struct.unpack_from('<4I', rules, 0)
        self.poke(0x80092874, 'I', RULES + second)
        self.poke(0x800926d4, '2I', GLYPH_BUFFER, GLYPH_BUFFER)
        self.poke(0x800928a0, 'B', 0)
        self.types = [4, 4]
        self.events, self.glyphs = [], []

    def poke(self, address, fmt, *values):
        self.cpu.mem_write(address & P, struct.pack('<' + fmt, *values))

    def peek(self, address, fmt):
        return list(struct.unpack('<' + fmt, self.cpu.mem_read(address & P, struct.calcsize('<' + fmt))))

    def _return(self, value=0):
        self.cpu.reg_write(UC_MIPS_REG_V0, value & 0xffffffff)
        self.cpu.reg_write(UC_MIPS_REG_PC, self.cpu.reg_read(UC_MIPS_REG_RA))

    def _stub(self, cpu, address, size, user):
        name, a = STUBS[address], [cpu.reg_read(UC_MIPS_REG_A0 + index) for index in range(3)]
        value = 0
        if name == 'type':
            value = self.types[a[0]]
        elif name == 'sound':
            self.events.append(['sound', a[0], 0])
        elif name == 'state':
            self.poke(0x80092794, 'i', a[0])
            self.events.append(['program_state', a[0], 0])
        elif name == 'load':
            self.poke(0x80098035 if a[0] == 0 else 0x80097919, 'B', a[1])
            self.events.append(['load_gear', a[0], a[1]])
        elif name == 'release':
            self.events.append(['release_gear', a[0], 0])
        elif name == 'help':
            self.events.append(['help', a[1] & 0xff, a[2]])
        elif name == 'stop':
            self.events.append(['stop_sounds', 0, 0])
        elif name in ('backdrop', 'capture', 'versus', 'tutorial'):
            self.events.append([name, 0, 0])
        elif address in (0x800891c0, 0x80031bdc):
            value = SCRATCH
        self._return(value)

    def _glyph(self, cpu, address, size, user):
        count = self.peek(0x800926dc, 'I')[0]
        assert count < 0x65, 'the glyph cap 0x65 was reached'
        code = cpu.reg_read(UC_MIPS_REG_A0)
        x, y = self.peek(0x800926e8, 'h')[0], self.peek(0x800926ec, 'h')[0]
        r, g, b = self.peek(0x800926f0, 'B')[0], self.peek(0x800926f4, 'B')[0], self.peek(0x800926f8, 'B')[0]
        self.glyphs.append([code, x, y, r, g, b])

    def _pause(self, cpu, address, size, user):
        # Only the fight update's call is cut short (it returns to 8007a048); the menu's own call (8007f8ec) runs.
        if cpu.reg_read(UC_MIPS_REG_RA) == 0x8007a048:
            self.paused = cpu.reg_read(UC_MIPS_REG_A0)
            self._return(0)

    def _pictures(self, cpu, address, size, user):
        self.events.append(['pictures', 0, 0])

    def _exit(self, cpu, address, size, user):
        self.events.append(['exit', 0, 0])

    def _marks(self, cpu, address, size, user):
        self.events.append(['marks', 0xc, 0])

    def call(self, entry, *arguments, count=2_000_000):
        cpu = self.cpu
        for index, value in enumerate(arguments):
            cpu.reg_write(UC_MIPS_REG_A0 + index, value & 0xffffffff)
        cpu.reg_write(UC_MIPS_REG_SP, STACK)
        cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(entry, RETURN, count=count)
        assert cpu.reg_read(UC_MIPS_REG_PC) == RETURN, f'{entry:#x} stopped at {cpu.reg_read(UC_MIPS_REG_PC):#x}'

    def record_index(self, pointer):
        if pointer == 0:
            return -1
        assert (pointer - RECORDS) % RECORD_SIZE == 0 and 0 <= (pointer - RECORDS) // RECORD_SIZE < 8, f'menu pointer {pointer:#x}'
        return (pointer - RECORDS) // RECORD_SIZE

    def state(self):
        state = {name: self.peek(address, 'B')[0] for name, address in BYTES.items()}
        state.update({name: self.peek(address, 'i')[0] for name, address in WORDS.items()})
        state.update({name: self.peek(address, 'h')[0] if name == 'motion_speed_half' else self.peek(address, 'B')[0] for name, address in HALVES.items()})
        state['current'] = self.record_index(self.peek(0x80092734, 'I')[0])
        state['previous'] = self.record_index(self.peek(0x80092738, 'I')[0])
        state['text'] = [self.peek(0x800926e8, 'h')[0], self.peek(0x800926ec, 'h')[0], *[self.peek(a, 'B')[0] for a in (0x800926f0, 0x800926f4, 0x800926f8)]]
        records = []
        for index in range(8):
            at = RECORDS + index * RECORD_SIZE
            records.append(self.peek(at + 0xa, 'h') + self.peek(at + 0x12, 'h') + self.peek(at + 0x14, '2h') + self.peek(at + 0x24, '4h'))
        state['records'] = records
        items = []
        for at in range(ITEMS_FIRST, ITEMS_END, 0x14):
            items.append(self.peek(at, '2B') + self.peek(at + 0x12, 'h'))
        state['items'] = items
        return state


def pause(m, rng):
    """80079f50..8007a044 of the fight update with random pad words, countdown, pad types, player 2's computer flag
    (+0xd0 bit 0x40 of the record in $s0), the scripted-bout byte and the game kind: the reader 800928fc and the mode
    80080c48 is called with (0 none)."""
    record = 0x80097010
    case = dict(pressed0=rng.choice((0, 0x800, rng.randrange(0x10000))), pressed1=rng.choice((0, 0x800, rng.randrange(0x10000))),
                countdown=rng.choice((0, 0x13, 0x14, rng.randrange(0x5b))), type0=rng.choice((0, 1, 4)), type1=rng.choice((0, 1, 4)),
                second_computer=rng.randrange(2), hp_floor=rng.choice((0, 0, 1)), game_kind=rng.choice((1, 2, 3, 4)), reader=rng.randrange(2))
    m.types = [case['type0'], case['type1']]
    m.poke(0x8005948c, 'H', case['pressed0']); m.poke(0x80059490, 'H', case['pressed1'])
    m.poke(0x8009263c, 'i', case['countdown'])
    m.poke(record + 0xd0, 'I', 0x40 if case['second_computer'] else 0)
    m.poke(0x800928c4, 'B', case['hp_floor']); m.poke(0x800928c8, 'i', case['game_kind']); m.poke(0x800928fc, 'B', case['reader'])
    m.paused = 0
    cpu = m.cpu
    cpu.reg_write(UC_MIPS_REG_S0, record)
    cpu.reg_write(UC_MIPS_REG_SP, STACK)
    cpu.emu_start(0x80079f50, 0x8007a048, count=10000)
    assert cpu.reg_read(UC_MIPS_REG_PC) == 0x8007a048
    case.update(result_reader=m.peek(0x800928fc, 'B')[0], mode=m.paused)
    return case


def pad(rng, rate):
    def word():
        value = 0
        for bit in PAD_BITS:
            if rng.random() < (0.12 if bit in (0x1000, 0x4000, 0x2000, 0x8000) else rate if bit in (0x20, 0x40) else 0.05):
                value |= bit
        return value
    stick = lambda: rng.choice((0x80, 0x80, 0x80, rng.randrange(256)))
    return dict(held0=word(), repeat0=word(), pressed0=word(), held1=word(), repeat1=word(), pressed1=word(),
                stick_x0=stick(), stick_y0=stick(), stick_x1=stick(), stick_y1=stick(),
                type0=rng.choice((4, 4, 4, 1, 0)), type1=rng.choice((4, 4, 1, 0)), vsync=rng.randrange(0x10000))


def scenario(menu_machine, rng, kind, frames):
    m = menu_machine
    m.events, m.glyphs = [], []
    progress = rng.randrange(0x40)
    m.poke(0x8006ef64, 'H', progress)
    launch = 1 if kind == 'open' else 0
    m.poke(0x8005061c, 'B', launch)
    m.poke(0x8006f980, 'I', 0)
    m.poke(0x800926dc, 'I', 0)
    # 800814ac: every record laid out, no record, list cursors 0 and 1.
    m.call(0x800814ac)
    for name, address in BYTES.items():
        if name not in ('launch',):
            m.poke(address, 'B', 0)
    for name in ('level', 'frame_rate', 'first_vibration', 'second_vibration', 'motion_option', 'practice', 'tether', 'rounds', 'first_computer', 'second_computer'):
        m.poke(BYTES[name], 'B', rng.randrange({'level': 3, 'frame_rate': 5, 'motion_option': 8, 'practice': 14, 'rounds': 4}.get(name, 2)))
    for name in ('game_kind', 'start', 'program_state', 'pictures_loaded', 'chosen', 'second_active', 'start_first', 'start_second', 'pending_help',
                 'first_on_gear', 'second_on_gear', 'continued', 'first_marks', 'second_marks'):
        m.poke(WORDS[name], 'i', 0)
    m.poke(WORDS['rounds_started'], 'i', rng.randrange(1, 4))
    m.poke(0x80092734, 'I', 0)
    m.poke(0x80092738, 'I', 0)
    # 8007eee8: the Gear list (filtered for launch 1).
    m.call(0x8007eee8, 1 if launch == 1 else 0)
    if kind == 'open':
        m.call(0x800809d8)
    elif kind == 'bout':
        m.poke(0x800928fc, 'B', rng.randrange(2))
        m.call(0x80080c48, 1)
    elif kind == 'practice':
        m.poke(0x800928fc, 'B', rng.randrange(2))
        m.call(0x80080c48, 2)
    else:
        # The options record (1) is named by no item of this build; it is entered directly to exercise its handlers and hook.
        m.poke(0x800928fc, 'B', rng.randrange(2))
        m.call(0x80080c48, 1)
        m.call(0x80080964, 1)
    start = m.state()
    start['gears'] = [m.peek(m.peek(m.peek(0x800928ec, 'I')[0] + 4 * index, 'I')[0], 'I')[0] for index in range(m.peek(0x80092888, 'I')[0])]
    start['progress'] = progress
    start_events = m.events
    steps = []
    rate = rng.choice((0.02, 0.05, 0.12))
    for frame in range(frames):
        p = pad(rng, rate)
        m.types = [p['type0'], p['type1']]
        m.poke(0x80059570, 'H', p['held0']); m.poke(0x80059574, 'H', p['held1'])
        m.poke(0x800594a4, 'H', p['repeat0']); m.poke(0x800594a8, 'H', p['repeat1'])
        m.poke(0x8005948c, 'H', p['pressed0']); m.poke(0x80059490, 'H', p['pressed1'])
        m.poke(0x80059430, 'B', p['stick_y0']); m.poke(0x80059434, 'B', p['stick_y1'])
        m.poke(0x80059438, 'B', p['stick_x0']); m.poke(0x8005943c, 'B', p['stick_x1'])
        m.poke(0x80059488, 'I', p['vsync'])
        m.poke(0x800926dc, 'I', 0)
        m.events, m.glyphs = [], []
        m.call(0x80081d2c)
        state = m.state()
        steps.append(dict(pad=p, events=m.events, glyphs=m.glyphs, state=state))
        if state['current'] < 0 or state['start'] != 0 or any(event[0] in ('exit', 'tutorial') for event in m.events):
            break
    return dict(kind=kind, start=start, start_events=start_events, steps=steps)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc', type=Path)
    parser.add_argument('--export-cases', type=Path, required=True)
    parser.add_argument('--scenarios', type=int, default=300)
    parser.add_argument('--frames', type=int, default=200)
    parser.add_argument('--seed', type=int, default=1)
    args = parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        executable = disc.executable()
        load = struct.unpack_from('<I', executable, 24)[0]
        module = struct.unpack_from('<I', executable, 2048 + 0x8004eab0 - load)[0]
        program = unpack(disc.file(disc.dirs[1] + module - 2))
        rules = unpack(battling_file(disc, DATA_DIRECTORY, RULES_FILE_ID))
    rng = random.Random(args.seed)
    cases = dict(schema=1, scenarios=[])
    kinds = ('open', 'open', 'bout', 'practice', 'options')
    for index in range(args.scenarios):
        machine = Menu(executable, program, rules)
        cases['scenarios'].append(scenario(machine, rng, kinds[index % len(kinds)], args.frames))
    machine = Menu(executable, program, rules)
    cases['pauses'] = [pause(machine, rng) for _ in range(20000)]
    args.export_cases.write_text(json.dumps(cases, separators=(',', ':')) + '\n')
    steps = sum(len(case['steps']) for case in cases['scenarios'])
    events = {}
    for case in cases['scenarios']:
        for step in case['steps']:
            for event in step['events']:
                events[event[0]] = events.get(event[0], 0) + 1
    records = sorted({step['state']['current'] for case in cases['scenarios'] for step in case['steps']})
    print(f'BATTLING_MENU_CASES scenarios={len(cases["scenarios"])} frames={steps} records={records} events={dict(sorted(events.items()))} '
          f'glyphs={sum(len(step["glyphs"]) for case in cases["scenarios"] for step in case["steps"])} '
          f'pauses={len(cases["pauses"])} paused={sorted({case["mode"] for case in cases["pauses"]})}')


if __name__ == '__main__':
    main()
