"""Retail oracle for party staging (FieldInterpreter.Party.cs): fe 18 (8008bdd8), fe c6 (8008bc80), fe 1a (8008b894 ->
8008b978) and fe 19 (8008c334 -> 8008c180 / 8008bf38).

Runs in the actor sandbox of retail_actor_cases.py. Live: the slot search 8008a790, the staging 8008a7dc, 8008b978 with the
entity creation 80080a74 (recorded), 8008d380 (recorded), the synchronous entry-0 run 800a1ec8 (the case's `16 c` entry
script runs through the live 16 handler), 80077268 and 80081c54, 8001acf0. Stubbed and recorded: the disc routines
800286cc (busy: the case's value), 80028a60, 80028470, 800288ec, 800295d8, the decoder 80032eb4, the free 800320e8,
DrawSync 800445d0 and the move 80084a40. Written before, read back after: the staging words 800adbc4 / 800adbc8 /
800adbcc, 800adb2c, the party characters 80062590, drawings 8006fabc, banks 8005a414, the recruited word +0x1d30 and the
Gear bytes +0x30c + 0xa4*c.

usage: retail_party_cases.py disc1.bin out.json [cases per opcode]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base
import retail_actor_cases as actors

STAGED, STREAM, DRAWINGS, BANKS = 0x800adbc4, 0x800adb2c, 0x8006fabc, 0x8005a414
BANK_BUFFERS = [0x801c0000, 0x801d4000, 0x801e8000]
EXTRA = {0x800286cc: 'cdbusy', 0x80028a60: 'cdwait', 0x80028470: 'cddir', 0x800288ec: 'cdfile', 0x800295d8: 'cdread',
         0x80032eb4: 'decode', 0x800320e8: 'free', 0x800445d0: 'drawsync', 0x80084a40: 'commit'}
RECORDED = {0x80080a74: 'recreate', 0x8008d380: 'placeat'}


class PartySandbox(actors.ActorSandbox):
    def __init__(self, image):
        super().__init__(image)
        actors.STUBS.update(EXTRA)
        for address in EXTRA: self.cpu.hook_add(UC_HOOK_CODE, self.stub, begin=address, end=address, user_data=address)
        for address in RECORDED: self.cpu.hook_add(UC_HOOK_CODE, self.record, begin=address, end=address, user_data=address)

    def record(self, cpu, address, size, user):
        args = [cpu.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1)]
        self.calls.append(dict(name=RECORDED[address], args=args, ra=cpu.reg_read(UC_MIPS_REG_RA)))

    def stub(self, cpu, address, size, user):
        super().stub(cpu, address, size, user)
        if EXTRA.get(address) == 'cdbusy': cpu.reg_write(actors.UC_MIPS_REG_V0, self.busy)

    def prepare(self, case):
        p = case['staging']; self.busy = p['busy']
        self.w(STAGED, struct.pack('<3I', p['staged'], p['character'], p['slot']))   # 800adbc4 / c8 / cc
        self.w(STAGED - 4, struct.pack('<I', 0x80150000))                            # 800adbc0: the read buffer
        self.w(STREAM, struct.pack('<I', p['stream']))
        for word in (0x800adbe0, 0x800adbe4, 0x800adbec): self.w(word, struct.pack('<i', -1))   # the field runs (800a1f98)
        self.w(DRAWINGS, struct.pack('<3I', *p['drawings'])); self.w(DRAWINGS + 12, struct.pack('<I', 0xff))
        self.w(BANKS, struct.pack('<3I', *BANK_BUFFERS))
        self.w(actors.PARTY_CHARACTERS + 12, struct.pack('<I', 0xff)); self.w(actors.PARTY_ACTORS + 12, struct.pack('<I', 0xff))
        self.w(actors.CAMPAIGN + 0x1d30, struct.pack('<H', p['recruited']))
        for character in range(12): self.w(actors.CAMPAIGN + 0x30c + 0xa4 * character, bytes([p['gears'][character]]))

    def collect(self, case, after):
        staged, character, slot = struct.unpack('<I', self.r(STAGED, 4))[0], struct.unpack('<I', self.r(STAGED + 4, 4))[0], struct.unpack('<I', self.r(STAGED + 8, 4))[0]
        after['staging'] = dict(staged=staged, character=character, slot=slot, drawings=list(struct.unpack('<3I', self.r(DRAWINGS, 12))),
                                recruited=struct.unpack('<H', self.r(actors.CAMPAIGN + 0x1d30, 2))[0], characters=list(struct.unpack('<3I', self.r(actors.PARTY_CHARACTERS, 12))))


OPCODES = (0x118, 0x1c6, 0x11a, 0x119)


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 100
    box = PartySandbox(image); rng = random.Random(20261111); cases = []
    for op in OPCODES:
        for _ in range(per):
            entities = [base.random_entity(rng) for _ in range(actors.ACTOR_COUNT)]
            count = rng.choice([0, 1, 2, 3, 3])
            members = rng.sample([0, 1, 2, 3, 5, 11], count) + [0xff] * (3 - count)
            change = rng.choice([0, 1, 1])
            # Party actors: distinct actors for the occupied slots (or none), 0xff past them.
            pool = rng.sample(range(4), 3); party = [pool[slot] if slot < count and rng.random() < 0.85 else 0xff for slot in range(3)]
            character = rng.choice([0, 1, 2, 3, 5, 11] + [m for m in members if m != 0xff])
            if op == 0x118: code = bytes([0xfe, 0x18, character, 0xfe, 0x1a])
            elif op == 0x1c6:
                word = 0x8000 | rng.choice([character, character, 0xff])
                variable = rng.randrange(0, 0x400, 2) if rng.random() < 0.2 else None
                code = bytes([0xfe, 0xc6]) + struct.pack('<H', word if variable is None else variable) + bytes([0xfe, 0x1a])
            elif op == 0x11a: code = bytes([0xfe, 0x1a])
            else: code = bytes([0xfe, 0x19, rng.choice([0, 1, 2, 3, 5, 11, 0xfd, 0xfe, 0xff, 0xfc])])
            entries = [[0x100] * 32 for _ in range(actors.ACTOR_COUNT)]
            staging = dict(staged=rng.choice([0xff, 0xff, 1]), slot=rng.randrange(3), character=character, busy=rng.choice([0, 0, 0, 1]), stream=rng.choice([0, 0, 0, 1]),
                           drawings=[rng.choice([0, 1, 2, 0x12, 0xff]) for _ in range(3)], recruited=rng.randrange(0x1000), gears=[rng.choice([0, 1, 5, 0xff]) for _ in range(12)])
            if op == 0x11a and rng.random() < 0.8: staging['staged'] = 1
            if op in (0x118, 0x1c6, 0x119) and rng.random() < 0.5: staging['staged'] = 0xff; staging['busy'] = staging['stream'] = 0
            if op == 0x11a and rng.random() < 0.9:
                # The entry-0 script fe 1a re-creates: `16 character` (a literal operand) then 00.
                matched = rng.randrange(actors.ACTOR_COUNT); entries[matched][0] = actors.START + len(code)
                code = code + bytes([0x16, staging['character'], 0x80, 0x00])
                if staging['character'] in members: party[members.index(staging['character'])] = rng.choice([matched, party[members.index(staging['character'])]])
            for e in entities: e['flags0'] &= ~0x40000
            controlled = rng.choice([a for a in party if a != 0xff] or [0])
            case = dict(code=code.hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(), entries=entries,
                        party=party, characters=members, ended=rng.randrange(2), gears=0, controlled=controlled, change=change, idle_marks=0,
                        held=0, field=rng.choice([0, 0, 0, 0x4000 | rng.randrange(0x1000)]), windows=[(0, 0, 0)] * 4, pad=0, alternate=0, view_heading=0, dialogues=[1] * 4,
                        in_gear=[rng.randrange(2) for _ in range(3)], vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=entities,
                        actors=[actors.actor_words(rng) for _ in range(actors.ACTOR_COUNT)], staging=staging)
            for words in case['actors']:
                words['velocity'] = [0, 0, 0]; words['object_flags'] &= ~0x200
                words['character'] = rng.choice([0, 1, 2, 3, 5, 0xff])
            if op == 0x11a: case['field'] = rng.randrange(0x4000)   # a Gear field's 8006f990 actor is not ported
            if op == 0x1c6 and variable is not None:
                # A variable operand holds a character (the party's identities 0..11) or 0xff.
                vars = bytearray.fromhex(case['vars']); struct.pack_into('<H', vars, variable, rng.choice([0, 1, 2, 3, 5, 11, 0xff])); case['vars'] = vars.hex()
            case['seed'] = rng.randrange(1 << 32); case['layers'] = 1
            case['after'] = box.run_case(case)
            if box.undefined: continue
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail party cases for {len(OPCODES)} opcodes')


if __name__ == '__main__':
    main()
