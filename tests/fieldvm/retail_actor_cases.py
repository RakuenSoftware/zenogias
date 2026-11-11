"""Retail oracle for the field interpreter's actor family (FieldInterpreter.Actors.cs).

Runs the original handlers (field overlay, table 800ae2a0) in the MIPS sandbox of retail_field_cases.py over generated
states. The engine routines the handlers call are stubbed and recorded with their arguments (walk-surface placement
8009e574, height 8009e810, sprite setup 80076ac0, entry placement 8009fa54 / 800a0c94, model speed 80021bcc, model
heading 80072254); everything the handlers write themselves is read back: the script entities, the object flags (field
entity +0x58), the actor words (+0x50/+0x52 of the field entity; +0x60 +0x64 +0x76 +0xe4 +0x104 +0x106 +0x108 of the
script entity), the party actors (8005a444), the controlled actor (800b226c), the yield and slot-ended globals.

usage: retail_actor_cases.py disc1.bin out.json [cases per opcode]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base

RETURN, SCRIPT_FILE, ACTORS, ENTITIES, VARS, ACTOR_COUNT, START = base.RETURN, base.SCRIPT_FILE, base.ACTORS, base.ENTITIES, base.VARS, base.ACTOR_COUNT, base.START
PARTY_CHARACTERS, PARTY_ACTORS, GEAR_GRAPHICS, CONTROLLED, CONTROLLED2 = 0x80062590, 0x8005a444, 0x800b2268, 0x800b226c, 0x800b233e
CHANGE, IDLE_MARKS, HELD, DIALOGUES, CAMPAIGN_POINTER, CAMPAIGN = 0x800adb1c, 0x800b21ce, 0x800b2176, 0x800c2a14, 0x8005a39c, 0x80100000
CURRENT_FIELD = 0x8004f34c
# 800afb1c: the sprite-bank section (u32 count, u32 offsets): a table of 0x40 members at 0x80120000.
BANKS_POINTER, BANKS = 0x800afb1c, 0x80120000
PAD, ALTERNATE, VIEW_HEADING, WINDOWS = 0x800afe9c, 0x800b2354, 0x800af98c, 0x800c2aa0
STUBS = {0x80085634: 'sound', 0x800821f4: 'animate', 0x80081f80: 'face', 0x80079288: 'encounter', 0x80081f5c: 'talk', 0x8009e574: 'place', 0x8009e810: 'height', 0x80076ac0: 'sprite', 0x8009fa54: 'entry', 0x800a0c94: 'sync', 0x80021bcc: 'speed', 0x80072254: 'turn'}


class ActorSandbox(base.Sandbox):
    def __init__(self, image):
        super().__init__(image)
        self.calls = []
        for address in STUBS: self.cpu.hook_add(UC_HOOK_CODE, self.stub, begin=address, end=address, user_data=address)

    # Stubs a subclass runs live instead (the encounter oracle runs 80079288 itself).
    live = frozenset()

    def prepare(self, case): pass

    def collect(self, case, after): pass

    def stub(self, cpu, address, size, user):
        if address in self.live: return
        sp = cpu.reg_read(UC_MIPS_REG_SP)
        args = [cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)] + list(struct.unpack('<3I', self.r(sp + 0x10, 12)))
        ra = cpu.reg_read(UC_MIPS_REG_RA)
        self.calls.append(dict(name=STUBS[address], args=[a - (1 << 32) if a & 0x80000000 else a for a in args], ra=ra))
        cpu.reg_write(UC_MIPS_REG_V0, 1 if STUBS[address] == 'talk' else 0); cpu.reg_write(UC_MIPS_REG_PC, ra)

    def run_case(self, case):
        cpu = self.cpu; cpu.mem_write(0, self.snapshot); self.calls = []
        header = bytearray(bytes.fromhex(case['bitmap'])) + struct.pack('<I', ACTOR_COUNT)
        for actor in range(ACTOR_COUNT): header += struct.pack('<32H', *case['entries'][actor])
        self.w(SCRIPT_FILE, header)
        code_base = SCRIPT_FILE + len(header)
        body = bytearray(0x400); code = bytes.fromhex(case['code']); body[START:START + len(code)] = code
        self.w(code_base, body)
        for address, value in ((0x800adbf8, SCRIPT_FILE), (0x800adc00, code_base), (0x800adbfc, ACTOR_COUNT), (0x800afb10, ACTORS),
                               (0x800b0078, ENTITIES), (0x800b06b8, ACTORS), (0x800afd1c, 0), (0x800b00c0, 0), (0x800affec, case['ended']),
                               (GEAR_GRAPHICS, case['gears']), (CONTROLLED, case['controlled']), (CHANGE, case['change']), (CAMPAIGN_POINTER, CAMPAIGN), (CURRENT_FIELD, case['field']), (BANKS_POINTER, BANKS)):
            self.w(address, struct.pack('<I', value))
        self.w(PARTY_ACTORS, struct.pack('<3I', *case['party'])); self.w(PARTY_CHARACTERS, struct.pack('<3I', *case['characters']))
        self.w(IDLE_MARKS, bytes([case['idle_marks']])); self.w(HELD, struct.pack('<h', case['held']))
        for window in range(4): self.w(DIALOGUES + window * 0x498, struct.pack('<h', case['dialogues'][window]))
        for window, (owner, busy, state) in enumerate(case['windows']):
            self.w(WINDOWS + window * 0x498 + 0x06, struct.pack('<h', busy)); self.w(WINDOWS + window * 0x498 + 0x0c, struct.pack('<h', state)); self.w(WINDOWS + window * 0x498 + 0x0e, struct.pack('<h', owner))
        self.w(PAD, struct.pack('<H', case['pad'])); self.w(ALTERNATE, bytes([case['alternate']])); self.w(VIEW_HEADING, struct.pack('<h', case['view_heading']))
        self.w(CAMPAIGN + 0x22b1, bytes(case['in_gear']))
        self.w(BANKS, struct.pack('<65I', 0x40, *(0x200 + member * 0x40 for member in range(0x40))))
        self.w(VARS, bytes.fromhex(case['vars']))
        for actor, entity in enumerate(case['entities']):
            field = ACTORS + actor * 0x5c; script = ENTITIES + actor * 0x200
            self.w(field + 0x4c, struct.pack('<I', ENTITIES + actor * 0x200)); self.w(field + 4, struct.pack('<I', 0x80110000 + actor * 0x100))
            self.write_entity(ENTITIES + actor * 0x200, entity)
            words = case['actors'][actor]
            self.w(field + 0x20, struct.pack('<3i', 0x7fff0000, 0x7fff0000, 0x7fff0000))
            self.w(script + 0xe2, bytes([words['counter']]))
            self.w(field + 0x50, struct.pack('<3H', *words['rotation'])); self.w(field + 0x58, struct.pack('<H', words['object_flags']))
            script = ENTITIES + actor * 0x200
            self.w(script + 0x60, struct.pack('<h', words['forward_x'])); self.w(script + 0x64, struct.pack('<h', words['forward_z']))
            self.w(script + 0x76, struct.pack('<H', words['speed'])); self.w(script + 0xe4, struct.pack('<H', words['character'])); self.w(script + 0xe8, struct.pack('<H', words['partner']))
            self.w(script + 0x104, struct.pack('<3H', *words['direction']))
            self.w(script + 0x20, struct.pack('<3i', *words['position'])); self.w(script + 0x30, struct.pack('<3i', *words['velocity'])); self.w(script + 0x40, struct.pack('<3i', *words['motion40']))
            self.w(script + 0xd0, struct.pack('<3i', *words['step'])); self.w(script + 0x102, struct.pack('<h', words['frames']))
            self.w(script + 0xe6, struct.pack('<h', words['idle'])); self.w(script + 0xe8, struct.pack('<H', words['partner'])); self.w(script + 0xea, struct.pack('<h', words['walk']))
        self.prepare(case)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        op = code[case['entities'][0]['pc'] - START]
        cpu.emu_start(self.table[op], RETURN, count=400000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f"handler for {op:02x} did not return")
        actors = []
        for actor in range(ACTOR_COUNT):
            field, script = ACTORS + actor * 0x5c, ENTITIES + actor * 0x200
            motion = dict(position=list(struct.unpack('<3i', self.r(script + 0x20, 12))), velocity=list(struct.unpack('<3i', self.r(script + 0x30, 12))), motion40=list(struct.unpack('<3i', self.r(script + 0x40, 12))),
                          step=list(struct.unpack('<3i', self.r(script + 0xd0, 12))), frames=struct.unpack('<h', self.r(script + 0x102, 2))[0])
            motion['drawn'] = list(struct.unpack('<3i', self.r(field + 0x20, 12))); motion['counter'] = self.r(script + 0xe2, 1)[0]
            actors.append(dict(**motion, rotation=list(struct.unpack('<3H', self.r(field + 0x50, 6))), partner=struct.unpack('<H', self.r(script + 0xe8, 2))[0], object_flags=struct.unpack('<H', self.r(field + 0x58, 2))[0],
                               forward_x=struct.unpack('<h', self.r(script + 0x60, 2))[0], forward_z=struct.unpack('<h', self.r(script + 0x64, 2))[0],
                               speed=struct.unpack('<H', self.r(script + 0x76, 2))[0], character=struct.unpack('<H', self.r(script + 0xe4, 2))[0],
                               direction=list(struct.unpack('<3H', self.r(script + 0x104, 6)))))
        after = dict(vars=self.r(VARS, 0x800).hex(), entities=[self.read_entity(ENTITIES + a * 0x200) for a in range(ACTOR_COUNT)], actors=actors,
                    windows=[struct.unpack('<h', self.r(WINDOWS + window * 0x498 + 0x0c, 2))[0] for window in range(4)],
                    party=list(struct.unpack('<3I', self.r(PARTY_ACTORS, 12))), in_gear=list(self.r(CAMPAIGN + 0x22b1, 3)), controlled=struct.unpack('<I', self.r(CONTROLLED, 4))[0],
                    calls=[call for call in self.calls if call['name'] not in ('sync', 'talk')],
                    yielded=struct.unpack('<I', self.r(0x800b00c0, 4))[0], ended=struct.unpack('<I', self.r(0x800affec, 4))[0])
        self.collect(case, after)
        return after


def instruction(rng, op):
    def u16(v): return struct.pack('<H', v & 0xffff)
    def literal_or_variable(values): return u16(0x8000 | rng.choice(values)) if rng.random() < 0.7 else u16(base.variable(rng))
    if op == 0x16: return bytes([op]) + literal_or_variable([0, 1, 2, 3, 5, 0xfc, 0xfd, 0xfe, 0xff, 11, 0x40])
    if op in (0x23, 0xa7, 0x0c, 0x46): return bytes([op])
    if op == 0x19:
        flags = rng.randrange(256)
        return bytes([op]) + b''.join(struct.pack('<h', rng.randrange(-3000, 3000)) if flags & mask else u16(base.variable(rng)) for mask in (0x80, 0x40)) + bytes([flags])
    if op == 0x1d: return bytes([op]) + struct.pack('<3h', rng.randrange(-3000, 3000), rng.randrange(-3000, 3000), rng.randrange(-500, 500))
    if op == 0x5f: return bytes([op, rng.randrange(8) if rng.random() < 0.8 else rng.randrange(16)])
    if op == 0x21: return bytes([op]) + literal_or_variable([0, 1, 0x100, 0x1000, 0x7fff])
    if op in (0xbd, 0xbe, 0xbf, 0xc0, 0xc1, 0xc2): return bytes([op]) + literal_or_variable([0, 1, 0x80, 0x400, 0x7ff])
    if op == 0x69: return bytes([op]) + u16(0x8000 | rng.randrange(16))
    if op == 0x22: return bytes([op])
    if op == 0x6a: return bytes([op]) + u16(0x8000 | rng.randrange(16))
    if op in (0x10, 0x11):
        # Variable operands only where the variable bank's random words keep the squared distance inside 32 bits; a
        # larger sum makes SquareRoot0 index outside its table, which the runtime refuses.
        flags = rng.randrange(256) | 0xe0
        start = bytes([op, 0]) + b''.join(struct.pack('<h', rng.randrange(-2000, 2000)) if flags & mask else u16(base.variable(rng)) for mask in (0x80, 0x40, 0x20)) + bytes([flags])
        return start + (bytes([op, 1]) if op == 0x10 else bytes([op, 1]) + u16(0x8000 | rng.choice([1, 3, 10, 40])))
    if op in (0xc4, 0xc5): return bytes([op, rng.choice([0, 0, 1, rng.randrange(256)])])
    if op in (0xe8, 0xe9): return bytes([op]) + u16(0x8000 | rng.choice([0, 1, 4, 0x40])) + u16(0x8000 | rng.choice([1, 2, 0x1f, 0x40])) + u16(0x8000 | rng.choice([0x1000, 0x1001, 0, 0x400, 0x800, 0x123]))
    if op == 0x27: return bytes([op, rng.choice([0, 1, 2, 3, 0xfb, 0xff, 0xfe])])
    if op == 0x0b: return bytes([op]) + literal_or_variable([0, 1, 2, 5, 9])
    if op == 0x115: return bytes([0xfe, 0x15]) + literal_or_variable([0, 1, 2, 5]) + literal_or_variable([0, 1, 3, 0x10])
    if op == 0x141: return bytes([0xfe, 0x41]) + u16(0x8000 | rng.choice([0, 1, 2, 3, 7]))
    raise ValueError(op)


OPCODES = [0x16, 0x23, 0xa7, 0x0c, 0x19, 0x1d, 0x5f, 0x21, 0x46, 0xbd, 0xbe, 0xbf, 0xc0, 0xc1, 0xc2, 0x0b, 0x115, 0x141, 0x69, 0x22, 0x6a, 0x27, 0x10, 0x11, 0xc4, 0xc5, 0xe8, 0xe9]


def actor_words(rng):
    return dict(position=[rng.randrange(-2000, 2000) << 16 | rng.randrange(0x10000) for _ in range(3)], velocity=[rng.randrange(-0x40000, 0x40000) for _ in range(3)], motion40=[rng.randrange(-0x40000, 0x40000) for _ in range(3)],
                step=[rng.randrange(-0x40000, 0x40000) for _ in range(3)], counter=rng.choice([0, 1, 5, 0x1d, 0x1e, 0x1f, 0x40]), frames=rng.choice([0, 1, 2, 5, 30, -1]), idle=rng.choice([0, 2, 0xff]), walk=rng.choice([0xff, 0xff, 3]),
                rotation=[rng.randrange(0x10000) for _ in range(3)], partner=rng.choice([0, 1, 2, 0xff, rng.randrange(0x10000)]), object_flags=rng.randrange(0x10000), forward_x=rng.randrange(-0x8000, 0x8000),
                forward_z=rng.randrange(-0x8000, 0x8000), speed=rng.randrange(0x10000), character=rng.randrange(0x10000), direction=[rng.randrange(0x10000) for _ in range(3)])


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 100
    box = ActorSandbox(image); rng = random.Random(20261112); cases = []
    for op in OPCODES:
        for _ in range(per):
            entities = [base.random_entity(rng) for _ in range(ACTOR_COUNT)]
            if op in (0xa7, 0x0c):
                if rng.random() < 0.3: entities[0]['flags0'] &= ~0x4000
                else: entities[0]['flags0'] |= 0x4000
            members = [rng.choice([0, 1, 2, 3, 5, 11]) for _ in range(3)]
            for slot in range(3):
                if rng.random() < 0.2: members[slot] = 0xff
            dialogues = [rng.choice([1, -1, 0x40]) for _ in range(4)]; held_word = 0
            if op in (0xa7, 0x0c) and entities[0]['flags0'] & 0x4000:
                roll = rng.random()
                if roll < 0.25: dialogues[rng.randrange(4)] = 0
                elif roll < 0.5: held_word = rng.choice([1, -1, 3])
            windows = [(rng.choice([0, 0, 1, 2, 5]), rng.choice([0, 0, 1]), rng.choice([0, 1, 7])) for _ in range(4)]
            if op in (0x10, 0x11):
                # Start form at the instruction or its continuation 9 bytes on; a usable speed (+0x76).
                if rng.random() < 0.5: entities[0]['pc'] = START + 9
                for slot in entities[0]['slots']: slot['flags'] = (slot['flags'] & ~0xffff) | rng.choice([0, 1, 5, 0xffff])
            case = dict(code=instruction(rng, op).hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(),
                        entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(ACTOR_COUNT)],
                        party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)], characters=members, ended=rng.randrange(2),
                        gears=rng.choice([0, 1]), controlled=rng.randrange(4), change=rng.choice([0, 0, 1]), idle_marks=rng.choice([0, 0, 1]),
                        held=held_word, field=rng.randrange(0x10000), windows=windows, pad=rng.choice([0, rng.randrange(0x10000), (rng.randrange(16) << 12) | rng.randrange(0x1000)]), alternate=rng.choice([0, 0, 1]), view_heading=rng.randrange(-0x800, 0x1000), dialogues=dialogues, in_gear=[rng.randrange(2) for _ in range(3)],
                        vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=entities, actors=[actor_words(rng) for _ in range(ACTOR_COUNT)])
            if op in (0xc4, 0xc5, 0xe8, 0xe9):
                for entity in entities: entity['flags12c'] = (entity['flags12c'] & ~0x20) | rng.choice([0, 0x20, 0x20])
            if op in (0x10, 0x11): case['actors'][0]['speed'] = rng.choice([0x40, 0x100, 0x200, 0x1000])
            case['after'] = box.run_case(case)
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail actor cases for {len(OPCODES)} opcodes')


if __name__ == '__main__':
    main()
