# SPDX-License-Identifier: AGPL-3.0-only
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
import retail_motion_cases as motion

STAGED, STREAM, DRAWINGS, BANKS = 0x800adbc4, 0x800adb2c, 0x8006fabc, 0x8005a414
TRIGGERS_POINTER, TRIGGERS, FOLLOW = 0x800adbf4, 0x80158000, 0x800af9d8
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
        self.cpu.hook_add(UC_HOOK_CODE, self.normal_clip, begin=0x8004a70c, end=0x8004a70c)

    # NormalClip 8004a70c: Unicorn has no COP2; the motion oracle's model of NCLIP (c9 / cb test the trigger quads with it).
    normal_clip = motion.MotionSandbox.normal_clip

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
        self.w(TRIGGERS_POINTER, struct.pack('<I', TRIGGERS)); self.w(TRIGGERS, b''.join(struct.pack('<12h', *quad) for quad in p['triggers']))
        self.w(FOLLOW, struct.pack('<i', p['follow']))
        if 'gear_actors' in p: self.w(0x8006f990, struct.pack('<3I', *p['gear_actors']))
        self.w(actors.ENTITIES + 0x124, struct.pack('<h', p['file'])); self.w(actors.ENTITIES + 0x120, struct.pack('<I', 0x80157000))

    def collect(self, case, after):
        staged, character, slot = struct.unpack('<I', self.r(STAGED, 4))[0], struct.unpack('<I', self.r(STAGED + 4, 4))[0], struct.unpack('<I', self.r(STAGED + 8, 4))[0]
        after['staging'] = dict(staged=staged, character=character, slot=slot, drawings=list(struct.unpack('<3I', self.r(DRAWINGS, 12))),
                                recruited=struct.unpack('<H', self.r(actors.CAMPAIGN + 0x1d30, 2))[0], follow=struct.unpack('<i', self.r(FOLLOW, 4))[0], file=struct.unpack('<h', self.r(actors.ENTITIES + 0x124, 2))[0],
                                gears=[self.r(actors.CAMPAIGN + 0x30c + 0xa4 * character, 1)[0] for character in range(12)], characters=list(struct.unpack('<3I', self.r(actors.PARTY_CHARACTERS, 12))))


OPCODES = (0x118, 0x1c6, 0x11a, 0x119, 0xbb, 0x1a1, 0xb7, 0xc9, 0xcb, 0x14e)


def quad(rng):
    """A trigger quad: four corners around a centre, in the order the edges' NormalClip expects or reversed."""
    cx, cz, y = rng.randrange(-300, 300), rng.randrange(-300, 300), rng.randrange(-200, 200)
    w, d = rng.randrange(1, 200), rng.randrange(1, 200)
    corners = [(cx - w, cz - d), (cx + w, cz - d), (cx + w, cz + d), (cx - w, cz + d)]
    if rng.random() < 0.5: corners.reverse()
    return [v for x, z in corners for v in (x, y if rng.random() < 0.8 else rng.randrange(-200, 200), z)]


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
            elif op == 0x119: code = bytes([0xfe, 0x19, rng.choice([0, 1, 2, 3, 5, 11, 0xfd, 0xfe, 0xff, 0xfc])])
            elif op == 0xbb: code = bytes([0xbb, rng.choice([0, 1, 2, 5, 11, 15, 16, 31, 0x20, 0xff])])
            elif op == 0x1a1:
                code = bytes([0xfe, 0xa1]) + struct.pack('<H', 0x8000 | rng.randrange(11)) + struct.pack('<H', 0x8000 | rng.choice([0, 1, 5, 0xff, 0x1ff]))
            elif op == 0xb7: code = bytes([0xb7])
            elif op in (0xc9, 0xcb): code = bytes([op, rng.randrange(4)]) + struct.pack('<H', rng.randrange(0x400))
            else: code = bytes([0xfe, 0x4e])
            entries = [[0x100] * 32 for _ in range(actors.ACTOR_COUNT)]
            staging = dict(staged=rng.choice([0xff, 0xff, 1]), slot=rng.randrange(3), character=character, busy=rng.choice([0, 0, 0, 1]), stream=rng.choice([0, 0, 0, 1]),
                           drawings=[rng.choice([0, 1, 2, 0x12, 0xff]) for _ in range(3)], recruited=rng.randrange(0x1000), gears=[rng.choice([0, 1, 5, 0xff]) for _ in range(12)],
                           triggers=[quad(rng) for _ in range(4)], follow=rng.randrange(-0x8000, 0x8000), file=rng.choice([-1, -1, 0x77a, 0x780]))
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
                words['position'] = [rng.randrange(-350, 350) << 16 | rng.randrange(0x10000) for _ in range(3)]; words['bounds'] = [rng.randrange(0x100) for _ in range(4)]
                words['character'] = rng.choice([0, 1, 2, 3, 5, 0xff])
            if op == 0x11a:
                case['field'] = rng.randrange(0x4000)
                if rng.random() < 0.4:
                    # A Gear field (8004f34c & 0xc000): each slot's Gear actor (8006f990 + 4*slot) re-created after the member.
                    case['field'] |= rng.choice([0x4000, 0x8000, 0xc000]); staging['gear_actors'] = [rng.randrange(actors.ACTOR_COUNT) for _ in range(3)]
            if op in (0x118, 0x1c6) and character == 11: case['field'] &= 0x3fff   # the guest has no Gear byte (8001acf0 reads past the records)
            if op in (0xc9, 0xcb) and rng.random() < 0.7:
                # The controlled actor near (often inside) the tested quad, its feet below the quad's height and its top above.
                q = staging['triggers'][code[1]]; xs, zs = [q[0], q[3], q[6], q[9]], [q[2], q[5], q[8], q[11]]
                words = case['actors'][controlled]
                x, z = rng.randrange(min(xs) - 10, max(xs) + 10), rng.randrange(min(zs) - 10, max(zs) + 10)
                y = q[1] + rng.choice([1, 5, 20, 0, -3]); words['bounds'][1] = rng.choice([0x60, 0x10, 30, 0])
                words['position'] = [x << 16 | rng.randrange(0x10000), y << 16 | rng.randrange(0x10000), z << 16 | rng.randrange(0x10000)]
            if op == 0x1c6 and variable is not None:
                # A variable operand holds a character (the party's identities 0..11) or 0xff.
                held = rng.choice([0, 1, 2, 3, 5, 11, 0xff])
                vars = bytearray.fromhex(case['vars']); struct.pack_into('<H', vars, variable, held); case['vars'] = vars.hex()
                if held == 11: case['field'] &= 0x3fff
            case['seed'] = rng.randrange(1 << 32); case['layers'] = 1
            case['after'] = box.run_case(case)
            if box.undefined: continue
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail party cases for {len(OPCODES)} opcodes')


if __name__ == '__main__':
    main()
