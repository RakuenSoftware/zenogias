"""Retail oracle for the actor frame's passes after the walks (FieldInterpreter.Collision.cs).

Runs, in the actor sandbox of retail_motion_cases.py (four actors), one of:
- step: the controlled actor's step 80084158 (a0 = actor, a1 = its record, a2 = its entity) against the other three: the
  circle (Square0 8004a414) and box (8008237c, its NormalClip 8004a70c) contacts, the carrier, push and shove words and
  the boarding record (+0x110 from the stubbed 80031bdc, 800825ac live). Its move 80084a40 is stubbed and recorded
  (actor, carrier top, carrier count).
- talk: the talk / contact check 8008399c with the frame's pressed word 800c2694 (the inline SQR at 80083e38 modelled
  like Square0, ratan2 8004b32c, the script entry 800a3090 live), its slot starts, the octants in +0x12c and 800adf64.
- follow: the party's followers 800815f0 over a trail (800b14f0, indexes 800b2360, 800c3910, 800b234e, 800b21cf), the
  velocity 80081f80 and 8009fa00 live, 800821f4 stubbed (+0xe8 compared).
- record: the trail write 80081c54 (a0 = actor).

usage: retail_collision_cases.py disc1.bin out.json [cases per kind]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_V0, UC_MIPS_REG_T0

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base
import retail_actor_cases as actors
import retail_motion_cases as motion

ENTITIES, ACTORS, ACTOR_COUNT = actors.ENTITIES, actors.ACTORS, actors.ACTOR_COUNT
TRAIL, TRAIL_INDEX, RECORDED, STAND, KEEP_UP = 0x800b14f0, 0x800b2360, 0x800c3910, 0x800b234e, 0x800b21cf
PRESSED, LATCH, DEBUG, SUSPENDED, HOLD = 0x800c2694, 0x800adf64, 0x800c268c, 0x800b21cc, 0x800b2176
MODEL, MODEL_STATE = 0x80110000, 0x80150000   # model a at MODEL + 0x100 * a; its +0x7c state block (+0xc = 0: no landing)
RECORDS = 0x80160800                          # the boarding records (+0x110) the stubbed 80031bdc hands out
ENTRIES = {'step': 0x80084158, 'talk': 0x8008399c, 'follow': 0x800815f0, 'record': 0x80081c54}


class CollisionSandbox(motion.MotionSandbox):
    def __init__(self, image):
        super().__init__(image)
        self.cpu.hook_add(UC_HOOK_CODE, self.commit, begin=0x80084a40, end=0x80084a40)
        self.cpu.hook_add(UC_HOOK_CODE, self.square, begin=0x80083e38, end=0x80083e38)

    def commit(self, cpu, address, size, user):
        # 80084a40(actor, carrier top, record, entity, count at sp+0x10): recorded, returns 0.
        sp = cpu.reg_read(UC_MIPS_REG_SP)
        args = [cpu.reg_read(UC_MIPS_REG_A0), cpu.reg_read(UC_MIPS_REG_A1), struct.unpack('<I', self.r(sp + 0x10, 4))[0]]
        self.commits.append([a - (1 << 32) if a & 0x80000000 else a for a in args])
        cpu.reg_write(UC_MIPS_REG_V0, 0); cpu.reg_write(UC_MIPS_REG_PC, cpu.reg_read(UC_MIPS_REG_RA))

    def square(self, cpu, address, size, user):
        # 80083e38..80083e60: lwc2 IR1..3 from [sp+0x90], SQR (no shift), swc2 MAC1..3 to [sp+0x88]: Unicorn has no COP2.
        sp = cpu.reg_read(UC_MIPS_REG_SP)
        source, target = struct.unpack('<I', self.r(sp + 0x90, 4))[0], struct.unpack('<I', self.r(sp + 0x88, 4))[0]
        values = [((v & 0xffff) ^ 0x8000) - 0x8000 for v in struct.unpack('<3I', self.r(source, 12))]
        self.w(target, struct.pack('<3I', *((v * v) & 0xffffffff for v in values)))
        cpu.reg_write(UC_MIPS_REG_T0, target); cpu.reg_write(UC_MIPS_REG_PC, 0x80083e64)

    def entry(self, case, op):
        c = case['collision']; kind = c['kind']; index = case['controlled']
        if kind in ('step', 'talk'):
            self.cpu.reg_write(UC_MIPS_REG_A0, index); self.cpu.reg_write(UC_MIPS_REG_A1, ACTORS + index * 0x5c); self.cpu.reg_write(UC_MIPS_REG_A2, ENTITIES + index * 0x200)
        elif kind == 'record': self.cpu.reg_write(UC_MIPS_REG_A0, c['actor'])
        return ENTRIES[kind], base.RETURN

    def prepare(self, case):
        c = case['collision']; self.commits = []; self.steps = []; self.blocked = 0
        self.w(DEBUG, struct.pack('<I', 1)); self.w(PRESSED, struct.pack('<H', c['pressed'])); self.w(LATCH, struct.pack('<I', c['latch']))
        self.w(SUSPENDED, bytes([c['suspended']])); self.w(motion.SETTLED, struct.pack('<I', 1)); self.w(motion.FREE_MOVE, struct.pack('<I', 0))
        self.w(0x800b2174, struct.pack('<h', 0)); self.w(0x800adc10, struct.pack('<I', 0))
        for actor, words in enumerate(case['actors']):
            script = ENTITIES + actor * 0x200; model = MODEL + actor * 0x100
            self.w(script + 0x74, bytes([words['carrier']])); self.w(script + 0xe3, bytes([words['counter3']])); self.w(script + 0x14, struct.pack('<I', words['material']))
            self.w(script + 0x110, struct.pack('<I', RECORDS + 0x10 * actor)); self.w(RECORDS + 0x10 * actor, struct.pack('<3H2xh', *words['carrier_record']))
            self.w(script + 0x134, struct.pack('<I', 0x80 if words['carrier_allocated'] else 0))
            self.w(model + 0x7c, struct.pack('<I', MODEL_STATE)); self.w(model + 0x84, struct.pack('<h', words['ground']))
            self.w(script + 0x50, struct.pack('<3i', *words['normal'])); self.w(script + 0x62, struct.pack('<h', 0))
            self.w(model + 0xac, struct.pack('<I', (words['speed'] & 0xfff) << 7))
        self.w(MODEL_STATE, bytes(0x20))
        trail = c['trail']
        for index, record in enumerate(trail['records']):
            at = TRAIL + 0x48 * index
            self.w(at, struct.pack('<IIhhh', record['flags0'], record['flags4'], *record['position']))
            self.w(at + 0x10, struct.pack('<HHH', record['ground'], record['animation'], record['direction']))
            self.w(at + 0x16, struct.pack('<4h', *record['triangles']))
            self.w(at + 0x20, struct.pack('<3i', *record['velocity'])); self.w(at + 0x30, struct.pack('<3i', *record['normal']))
            self.w(at + 0x40, struct.pack('<I', record['material'])); self.w(at + 0x44, bytes([record['layer']]))
        self.w(TRAIL_INDEX, struct.pack('<3I', *trail['index'])); self.w(RECORDED, struct.pack('<i', trail['recorded']))
        self.w(STAND, struct.pack('<h', trail['stand'])); self.w(KEEP_UP, bytes([trail['keep_up']]))

    def stub(self, cpu, address, size, user):
        super().stub(cpu, address, size, user)
        if actors.STUBS.get(address) == 'alloc': cpu.reg_write(UC_MIPS_REG_V0, RECORDS + 0x100)   # 80031bdc(12): a fresh boarding record

    def collect(self, case, after):
        super().collect(case, after)
        words = []
        for actor in range(ACTOR_COUNT):
            script = ENTITIES + actor * 0x200
            record_at = struct.unpack('<I', self.r(script + 0x110, 4))[0]
            words.append(dict(carrier=self.r(script + 0x74, 1)[0], counter3=self.r(script + 0xe3, 1)[0], record=list(struct.unpack('<3H2xh', self.r(record_at, 10))),
                              allocated=struct.unpack('<I', self.r(script + 0x134, 4))[0] & 0x80))
        trail = []
        for index in range(32):
            at = TRAIL + 0x48 * index
            f0, f4, x, y, z = struct.unpack('<IIhhh', self.r(at, 14)); ground, animation, direction = struct.unpack('<HHH', self.r(at + 0x10, 6))
            trail.append(dict(flags0=f0, flags4=f4, position=[x, y, z], ground=ground, animation=animation, direction=direction,
                              velocity=list(struct.unpack('<3i', self.r(at + 0x20, 12))), normal=list(struct.unpack('<3i', self.r(at + 0x30, 12))),
                              material=struct.unpack('<I', self.r(at + 0x40, 4))[0], layer=self.r(at + 0x44, 1)[0]))
        after['collision'] = dict(actors=words, commits=self.commits, latch=struct.unpack('<I', self.r(LATCH, 4))[0],
                                  index=list(struct.unpack('<3I', self.r(TRAIL_INDEX, 12))), recorded=struct.unpack('<i', self.r(RECORDED, 4))[0], trail=trail)


def record(rng):
    return dict(flags0=rng.choice([0, 0x800, rng.randrange(1 << 32)]), flags4=rng.randrange(1 << 32), position=[rng.randrange(-2000, 2000) for _ in range(3)], ground=rng.randrange(0x10000),
                animation=rng.choice([0, 1, 2, 6, 0xff]), direction=rng.randrange(0x1000), triangles=[rng.randrange(0x200) for _ in range(4)],
                velocity=[rng.randrange(-0x40000, 0x40000) for _ in range(3)], normal=[rng.randrange(-4096, 4097) for _ in range(3)], material=rng.randrange(1 << 32), layer=rng.randrange(4))


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 500
    box = CollisionSandbox(image); rng = random.Random(20261111); cases = []; failures = 0
    for kind in ('step', 'talk', 'follow', 'record'):
        made = 0
        while made < per:
            entities = [base.random_entity(rng) for _ in range(ACTOR_COUNT)]
            words = [actors.actor_words(rng) for _ in range(ACTOR_COUNT)]
            controlled = rng.randrange(ACTOR_COUNT)
            cx, cy, cz = rng.randrange(-1000, 1000), rng.randrange(-500, 500), rng.randrange(-1000, 1000)
            for actor, (e, w) in enumerate(zip(entities, words)):
                # Actors near the controlled one: within reach of the circles and boxes, heights overlapping or not.
                spread = rng.choice([0, 8, 24, 64, 200])
                w['position'] = [(cx + rng.randrange(-spread, spread + 1)) << 16 | rng.randrange(0x10000), (cy + rng.choice([0, 0, rng.randrange(-80, 80)])) << 16 | rng.randrange(0x10000),
                                 (cz + rng.randrange(-spread, spread + 1)) << 16 | rng.randrange(0x10000)]
                w['velocity'] = [rng.choice([0, rng.randrange(-0x80000, 0x80000)]) for _ in range(3)]
                w['bounds'] = [rng.choice([0, 8, 16, 0x20]), rng.choice([0, 0x10, 0x30, 0x60]), rng.choice([0, 8, 16, 0x20]), rng.choice([0, 4, 0x10, 0x20])]
                w['carrier'] = rng.choice([0xff, 0xff, 0xff] + [a for a in range(ACTOR_COUNT) if a != actor]); w['counter3'] = rng.choice([0, 8, 0x1e, 0x20, 0x2f, 0x30, 0xff])
                w['material'] = rng.choice([0, 0, 0x400000, rng.randrange(1 << 32)]); w['ground'] = rng.choice([w['position'][1] >> 16, rng.randrange(-500, 500)])
                w['carrier_record'] = [rng.randrange(0x10000) for _ in range(3)] + [rng.randrange(-0x8000, 0x8000)]; w['carrier_allocated'] = rng.random() < 0.5
                w['normal'] = [rng.randrange(-4096, 4097) for _ in range(3)]
                w['object_flags'] = 0x200 | (rng.randrange(0x10000) & ~0xfc0) | (0x40 if rng.random() < 0.3 else 0)
                if rng.random() < 0.3: w['object_flags'] |= 0x20
                w['speed'] = rng.choice([0x100, 0x80, 0x200])   # model rate +0xac = speed & 0xfff: never 0 (80022974 divides by it)
                w['character'] = rng.choice([0, 1, 2, 3, 0xff]); w['model_speed'] = rng.choice([0, 0x40000]); w['scales'] = [rng.choice([0x1000, 0x800]), 0x1000, rng.choice([0x1000, 0x800])]
                e['flags0'] = (e['flags0'] & ~1) | (1 if rng.random() < 0.1 else 0)
                for bit in (0x2000, 0x80, 0x10, 0x40800, 0x10000, 0x220000, 0xa20000, 0x8000000, 0x1000000):
                    e['flags0'] = (e['flags0'] | bit) if rng.random() < 0.25 else (e['flags0'] & ~bit)
                e['flags4'] = rng.randrange(1 << 32) & ~0x80 & ~0x22000   # no model surfaces (80083288) and no Gear carriers (801e8670)
                if kind == 'talk' and rng.random() < 0.3: e['flags4'] |= rng.choice([0x80, 0x100, 0x180])
                if rng.random() < 0.5: e['flags4'] &= ~0x4000000
                for slot in e['slots']:
                    if rng.random() < 0.4: slot['flags'] |= 0x3c0000
                    if rng.random() < 0.5: slot['flags'] &= ~0x400000
            if kind == 'follow':
                # Followers: idle-marked party characters, drawn.
                for actor, (e, w) in enumerate(zip(entities, words)):
                    if actor != controlled and rng.random() < 0.8:
                        e['flags0'] |= 0x1000000; w['object_flags'] &= ~0x20; w['character'] = rng.choice([0, 1, 2, 3])
            if kind == 'step':
                # Most others within reach of the controlled actor's circle.
                for actor, w in enumerate(words):
                    if actor != controlled and rng.random() < 0.7:
                        w['position'] = [(words[controlled]['position'][axis] + (rng.randrange(-12, 13) << 16 if axis != 1 else rng.choice([0, 0, -0x100000, -0x300000, 0x80000]))) & 0xffffffff for axis in range(3)]
                        w['position'] = [v - (1 << 32) if v & 0x80000000 else v for v in w['position']]
                        w['bounds'][3] = rng.choice([0x10, 0x20]); w['bounds'][1] = rng.choice([0x10, 0x30])
            entities[controlled]['flags0'] &= ~1
            if kind == 'step': entities[controlled]['flags0'] &= ~0x10000 if rng.random() < 0.8 else ~0
            trail = dict(records=[record(rng) for _ in range(32)], index=[rng.randrange(32) for _ in range(3)], recorded=rng.choice([-1, 0]), stand=rng.choice([0, 0, 1]), keep_up=rng.choice([0, 0, 0, 1]))
            if rng.random() < 0.5: trail['index'][1] = (trail['index'][0] + rng.choice([10, 10, 0, 3])) & 0x1f
            if rng.random() < 0.5: trail['index'][2] = (trail['index'][0] + rng.choice([20, 20, 0, 5])) & 0x1f
            collision = dict(kind=kind, pressed=rng.choice([0, 0x20, 0x20, rng.randrange(0x10000)]), latch=rng.choice([0, 1]), suspended=rng.choice([0, 0, 0, 1]), trail=trail, actor=controlled)
            case = dict(code='a7', bitmap=bytes(0x80).hex(), entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(ACTOR_COUNT)], party=[0xff, 0xff, 0xff],
                        characters=rng.choice([[0, 1, 2], [1, 0xff, 0xff], [2, 3, 0xff], [3, 2, 1]]), ended=0, gears=0, controlled=controlled, change=0, idle_marks=0, held=0, field=0,
                        windows=[(0, 0, 0)] * 4, pad=0, alternate=0, view_heading=0, dialogues=[1, 1, 1, 1], in_gear=[0, 0, 0], vars=bytes(0x800).hex(), entities=entities, actors=words,
                        collision=collision,
                        motion=dict(settled=1, tick=0, blocked=False, triangle=0, materials=[0, 0, 0, 0], normal=[0, -4096, 0], launch=0, jump_animation=3, ground=0, push_scale=0x1000,
                                    push_heading=0, suspended=collision['suspended'], material=words[0]['material'], counter3=words[0]['counter3'], fall=0, scale=[0x1000, 0x1000]))
            for w in words: w['model82'] = 0; w['model2c'] = 0
            try: case['after'] = box.run_case(case)
            except Exception as error:   # a state the routine cannot run (unicorn fault): not a case
                continue
            cases.append(case); made += 1
    Path(out).write_text(json.dumps(cases))
    starts = sum(1 for c in cases if c['collision']['kind'] == 'talk' and any(a['slots'] != b['slots'] for a, b in zip(c['entities'], c['after']['entities'])))
    print(f'{len(cases)} retail collision cases ({per} per kind); talk cases that start a script: {starts}')


if __name__ == '__main__':
    main()
