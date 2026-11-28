# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field SOUND opcodes (74, fe0e, fe0f, fe5d, fe62..fe66, fe8c, feb0).

Runs the original handlers in the same MIPS sandbox as retail_field_cases.py. The routines the handlers call into the
sound layer are hooked: each records its arguments (the strings RecordingFieldSound writes) and returns, so a case
holds exactly which sound-service call retail makes, with which values, plus the PC / yield effects. Hooked:
800855c8 field sound, 80085634 sound-or-stop, 8003a450 channel fade, 8003a344 channel volume, 8003a55c channel pan,
8003a5d0 playing tracks (returns the case's mask), 8003a89c / 8003a948 / 8003a838 music volume / pitch / tempo (a0 must be the music
handle at 80062528), 8008a558 disc busy (returns the case's flag); fe b0 phase 0: 80038310 bank free (a0 must be the
slot's handle), 80028470 directory, 800288ec size, 80031bdc allocation, 800295d8 read, 80028a60; phase 1: 80037fd8
bank load (records bank-finish), 8003bdfc, 800320e8.
State words set per case: 8004f36c music started, 8004f324 requested music, 800adb1c field change, 8004f370 = 0.

usage: retail_field_sound_cases.py disc1.bin out.json [per-opcode]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0, UC_MIPS_REG_RA, UC_MIPS_REG_PC

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base

MUSIC_HANDLE, SLOTS = 0x8013a000, 0x80062518


def s32(value): return value - (1 << 32) if value & 0x80000000 else value


class SoundSandbox(base.Sandbox):
    def __init__(self, image):
        super().__init__(image)
        self.calls = []; self.case = None; self.read = {}
        hooks = {
            0x800855c8: lambda a: self.calls.append(f'sound {a[0]} {a[1]} {a[2]} {a[3]}'),
            0x80085634: lambda a: self.calls.append(f'sound-or-stop {a[0]} {a[1]}'),
            0x8003a450: lambda a: self.calls.append(f'fade-channel {a[0]} {a[1]} {a[2]}'),
            0x8003a344: lambda a: self.calls.append(f'channel-volume {a[0]} {a[1]}'),
            0x8003a55c: lambda a: self.calls.append(f'pan-channel {a[0]} {a[1]}'),
            0x8003a5d0: self.playing,
            0x8003a89c: lambda a: self.music('fade-music', a),
            0x8003a948: lambda a: self.music('shift-music', a),
            0x8003a838: lambda a: self.music('tempo-music', a),
            0x8008a558: lambda a: -1 if self.case['sound']['busy'] else 0,
            0x80038310: self.free,
            0x80028470: lambda a: self.read.__setitem__('current', a[0] + a[1]),
            0x800288ec: lambda a: 0x1000,
            0x80031bdc: lambda a: 0x80170000,
            0x800295d8: lambda a: self.read.update(file=a[0], directory=self.read.get('current')) or 0,
            0x80028a60: lambda a: 0,
            0x80037fd8: lambda a: self.calls.append('bank-finish') or 0x7777,
            0x80085eec: lambda a: self.calls.append('close-held'),
            0x8003a20c: lambda a: self.calls.append(f'stop-channel {a[0]}'),
            0x80039f9c: lambda a: self.calls.append(f'play-channel {a[0]} {a[1]} {a[2]} {a[3]}'),
            0x80086200: self.project,
            0x8001b66c: lambda a: self.calls.append('release'),
            0x80085b20: lambda a: self.calls.append(f'request {a[0]}'),
            0x8003bdfc: lambda a: 0,
            0x800320e8: lambda a: 0,
        }
        def hook(uc, address, size, data):
            if address not in hooks: return
            args = [s32(uc.reg_read(r)) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)]
            result = hooks[address](args)
            uc.reg_write(UC_MIPS_REG_V0, (result or 0) & 0xffffffff)
            uc.reg_write(UC_MIPS_REG_PC, uc.reg_read(UC_MIPS_REG_RA))
        for address in hooks: self.cpu.hook_add(UC_HOOK_CODE, hook, begin=address, end=address)

    def playing(self, a):
        if a[0] != -1: raise RuntimeError('8003a5d0 called with a sound id')
        self.calls.append('playing'); return self.case['sound']['tracks']

    def music(self, name, a):
        if a[0] & 0xffffffff != MUSIC_HANDLE: raise RuntimeError(f'{name} on {a[0]:x}, not the music handle')
        self.calls.append(f'{name} {a[1]} {a[2]}')

    def project(self, a):
        x = self.case['sources']['screen_x'][a[0]]
        self.w(a[1] & 0xffffffff, struct.pack('<i', x)); self.w(a[2] & 0xffffffff, struct.pack('<i', 112))

    def free(self, a):
        self.read['freed'] = a[0] & 0xffffffff

    def run(self, case):
        self.case = case; self.calls = []; self.read = {}
        sound = case['sound']
        original = self.w
        def prepare():
            original(0x8004f36c, struct.pack('<I', 1 if sound['music_active'] else 0))
            original(0x8004f324, struct.pack('<I', sound['requested']))
            original(0x800adb1c, struct.pack('<I', 1 if sound['field_change'] else 0))
            original(0x8004f370, struct.pack('<I', 0))
            original(0x80062528, struct.pack('<I', MUSIC_HANDLE))
            original(SLOTS, struct.pack('<4I', *(0x5100 + slot for slot in range(4))))
            original(0x800afd18, struct.pack('<I', sound['phase_slot']))
            if 'sources' in case:
                src = case['sources']
                for k in range(3): original(0x800afe88 + 6 * k, struct.pack('<3H', src['voices'][2 * k], src['voices'][2 * k + 1], 0))
                original(0x800b22e0, struct.pack('<h', src['listener'])); original(0x800b21ac, struct.pack('<h', src['range']))
                original(0x800b226c, struct.pack('<i', src['controlled']))
                for actor, (sid, vol, mode) in enumerate(src['entity_sound']):
                    base_address = base.ENTITIES + actor * 0x200
                    original(base_address + 0x10a, struct.pack('<H', sid)); original(base_address + 0x10c, bytes([vol, mode]))
            original(0x8004f308, struct.pack('<i', sound['pending']))
            original(0x8004f340, struct.pack('<i', sound['start_volume']))
            original(0x8004f354, struct.pack('<I', 1 if sound['bank_loading'] else 0))
            original(0x800adbdc, struct.pack('<i', -1 if sound['running'] else 0))
        # The base run writes memory then starts the handler; prepare the sound words between the two.
        start = self.cpu.emu_start
        def emu_start(*args, **kwargs):
            prepare(); return start(*args, **kwargs)
        self.cpu.emu_start = emu_start
        saved = self.table[0x13]
        if case.get('sources', {}).get('frame'): self.table[0x13] = 0x80086908
        try: after = super().run(case)
        finally: self.cpu.emu_start = start; self.table[0x13] = saved
        if 'freed' in self.read:
            slot = struct.unpack('<I', self.r(0x800afd18, 4))[0]
            if self.read['freed'] != 0x5100 + slot: raise RuntimeError('fe b0 freed another slot than it names')
            directory, file = self.read['directory'], self.read['file']
            resource = file - 2 if directory == 0x1c else file - 0x1f + 0x80 if directory == 0x2d else None
            if resource is None: raise RuntimeError(f'fe b0 read directory {directory:x}')
            self.calls.insert(0, f'bank-begin {slot} {resource}')
        if 'bank-finish' in self.calls:
            slot = sound['phase_slot']
            if struct.unpack('<I', self.r(SLOTS + 4 * slot, 4))[0] != 0x7777: raise RuntimeError('fe b0 phase 1 stored the bank elsewhere')
        after['calls'] = self.calls
        if 'sources' in case:
            after['sources'] = dict(voices=[v for k in range(3) for v in struct.unpack('<2H', self.r(0x800afe88 + 6 * k, 4))], listener=struct.unpack('<h', self.r(0x800b22e0, 2))[0],
                                   range=struct.unpack('<h', self.r(0x800b21ac, 2))[0],
                                   entity_sound=[[struct.unpack('<H', self.r(base.ENTITIES + a * 0x200 + 0x10a, 2))[0], *self.r(base.ENTITIES + a * 0x200 + 0x10c, 2)] for a in range(base.ACTOR_COUNT)])
        after['music'] = list(struct.unpack('<i', self.r(0x8004f324, 4))) + list(struct.unpack('<i', self.r(0x8004f308, 4))) + list(struct.unpack('<i', self.r(0x8004f340, 4)))
        return after


def operand(rng, signed=False):
    if rng.random() < 0.6: return struct.pack('<H', 0x8000 | rng.randrange(0, 0x80))
    return struct.pack('<H', base.variable(rng))


def instruction(rng, op):
    if op == 0x74: return bytes([op]) + (struct.pack('<H', 0x8000) if rng.random() < 0.2 else operand(rng))
    sub = op & 0xff
    if sub in (0x5d,): return bytes([0xfe, sub]) + operand(rng) + operand(rng) + operand(rng)
    if sub == 0x66: return bytes([0xfe, sub]) + operand(rng) + operand(rng) + operand(rng) + struct.pack('<H', 0x8000 | rng.randrange(0, 10))
    if sub == 0x65: return bytes([0xfe, sub]) + (struct.pack('<H', 0x8000) if rng.random() < 0.2 else operand(rng)) + struct.pack('<H', 0x8000 | rng.randrange(0, 10))
    if sub in (0x62, 0x63): return bytes([0xfe, sub]) + operand(rng) + struct.pack('<H', 0x8000 | rng.randrange(0, 8))
    if sub == 0x8c: return bytes([0xfe, sub]) + operand(rng) + struct.pack('<H', 0x8000 | rng.randrange(0, 8)) + operand(rng)
    if sub == 0x64: return bytes([0xfe, sub]) + struct.pack('<H', 0x8000 | rng.choice([1, 2, 4, 8, 0x10, 0x3f, rng.randrange(0x80)]))
    if sub == 0x10: return bytes([0xfe, sub]) + operand(rng) + operand(rng)
    if sub == 0x0e: return bytes([0xfe, sub]) + operand(rng) + operand(rng)
    if sub == 0x0f:
        flags = rng.choice([0, 0x40, 0x80, 0xc0])
        a = struct.pack('<h', rng.randrange(-24, 25)) if flags & 0x80 else struct.pack('<H', base.variable(rng))
        b = struct.pack('<h', rng.randrange(0, 0x200)) if flags & 0x40 else struct.pack('<H', base.variable(rng))
        return bytes([0xfe, sub]) + a + b + bytes([flags])
    if op in (0x72, 0x75): return bytes([op]) + (struct.pack('<H', 0x8000 | rng.choice([0xff, rng.randrange(0, 0x60)])) if rng.random() < 0.7 else struct.pack('<H', base.variable(rng)))
    if op == 0x13: return bytes([0x13])
    if sub in (0x13, 0x14): return bytes([0xfe, sub]) + (struct.pack('<H', 0x8000) if rng.random() < 0.2 else operand(rng)) + operand(rng)
    if sub == 0x8a: return bytes([0xfe, sub]) + struct.pack('<H', 0x8000 | rng.randrange(0, 4))
    if sub == 0x98: return bytes([0xfe, sub]) + struct.pack('<H', 0x8000 | rng.choice([0x3ff, 0x200, 0x100, rng.randrange(1, 0x800)]))
    if op == 0x13: return bytes([0x13])
    if sub == 0xb0:
        if rng.random() < 0.5: return bytes([0xfe, sub, 1])
        resource = rng.choice([rng.randrange(0, 0x40), 0x80 | rng.randrange(0, 0x40)])
        return bytes([0xfe, sub, 0]) + struct.pack('<H', 0x8000 | rng.randrange(0, 4)) + struct.pack('<H', 0x8000 | resource)
    raise ValueError(op)


OPCODES = [0x13, 0x113, 0x114, 0x18a, 0x198, 0x72, 0x75, 0x74, 0x15d, 0x162, 0x163, 0x164, 0x165, 0x166, 0x18c, 0x10e, 0x10f, 0x110, 0x1b0]


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 100
    box = SoundSandbox(image); rng = random.Random(20261112); cases = []
    for op in OPCODES:
        for _ in range(per):
            case = dict(code=instruction(rng, op).hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(),
                        entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(base.ACTOR_COUNT)],
                        party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)], pad=0, accumulated=0, ended=rng.randrange(2),
                        vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=[base.random_entity(rng) for _ in range(base.ACTOR_COUNT)],
                        camera=base.camera_block(rng), screen=base.screen_block(rng), release=rng.randrange(4), positions=[[rng.randrange(-0x40000000, 0x40000000) for _ in range(3)] for _ in range(base.ACTOR_COUNT)],
                        sound=dict(music_active=rng.random() < 0.5, requested=rng.choice([0xff, rng.randrange(0, 0x60)]), field_change=rng.random() < 0.5,
                                   busy=rng.random() < 0.2, pending=rng.choice([-1, 0, 0]), start_volume=rng.choice([-1, 0]), bank_loading=rng.random() < 0.2, running=rng.random() < 0.8, tracks=rng.choice([0, rng.randrange(1 << 24)]), phase_slot=rng.randrange(4)))
            if op in (0x13, 0x113, 0x114, 0x18a, 0x198):
                def voice(): return [rng.randrange(4), rng.randrange(1, 400)] if rng.random() < 0.5 else [0xffff, 0xffff]
                case['sources'] = dict(frame=op == 0x13, voices=voice() + voice() + voice(), listener=rng.choice([0, 0, 1, 2, 3]),
                                       range=rng.choice([0x3ff, 0x200, rng.randrange(0x40, 0x800)]), controlled=rng.randrange(4),
                                       entity_sound=[[rng.randrange(1, 400), rng.randrange(256), rng.choice([0xff, 0, 0x80])] for _ in range(base.ACTOR_COUNT)],
                                       screen_x=[rng.randrange(-40, 360) for _ in range(base.ACTOR_COUNT)])
                for actor in range(base.ACTOR_COUNT):
                    case['positions'][actor] = [rng.randrange(-0x2000000, 0x2000000) for _ in range(3)]
            case['after'] = box.run(case)
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail sound cases for {len(OPCODES)} opcodes')


if __name__ == '__main__':
    main()
