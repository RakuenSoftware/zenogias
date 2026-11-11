"""Retail oracle for the per-frame actor update (FieldInterpreter.ActorFrame, 8008110c's actor loop).

Runs the loop body 8008120c..80081378 for actor 0 in the actor sandbox of retail_actor_cases.py: the walk 80082bb8 with
its velocity 80081f80, the surface motion 80082620 (push, slope, slip; the triangle normal +0x50..+0x58, push scale
800b218c, heading 800b2178 and 800b21cc from the case), the still check 8008492c, the zone check 80082494 (its NormalClip 8004a70c modelled: no COP2 in Unicorn) and the material
read 80080968 run live; the walkmesh moves 8007b814 / 8007bac0 are stubbed (the step they are handed is recorded, the
case says whether the walk is blocked), as are 800821f4 (sprite animation) and 800245d8 (model animation). Actors 1..3 are left out of the loop (object flags & 0xf80 != 0x200).

usage: retail_motion_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_S2, UC_MIPS_REG_S3

sys.path.insert(0, str(Path(__file__).resolve().parent))
import retail_field_cases as base
import retail_actor_cases as actors

EXTRA = {0x8007b814: 'walkmesh', 0x8007bac0: 'walkmesh', 0x800245d8: 'model'}
SETTLED, FREE_MOVE, CONTROL_TICK = 0x800adc0c, 0x800adb98, 0x800adb68
PUSH_SCALE, PUSH_HEADING, PARTY_SUSPENDED = 0x800b218c, 0x800b2178, 0x800b21cc
TRIANGLE_TABLES, MATERIALS, TABLES = 0x800afb24, 0x800afb20, 0x80130000


class MotionSandbox(actors.ActorSandbox):
    live = frozenset([0x80081f80, 0x80080968])

    def __init__(self, image):
        super().__init__(image)
        actors.STUBS.update(EXTRA)
        self.cpu.hook_add(UC_HOOK_CODE, self.normal_clip, begin=0x8004a70c, end=0x8004a70c)
        for address in EXTRA:
            self.cpu.hook_add(UC_HOOK_CODE, self.walkmesh, begin=address, end=address, user_data=address)
            self.cpu.hook_add(UC_HOOK_CODE, self.stub, begin=address, end=address, user_data=address)

    def normal_clip(self, cpu, address, size, user):
        # NormalClip 8004a70c (mtc2 SXY0..2, NCLIP, mfc2 MAC0): Unicorn has no COP2, so the coprocessor's NCLIP is modelled:
        # MAC0 = SX0*SY1 + SX1*SY2 + SX2*SY0 - SX0*SY2 - SX1*SY0 - SX2*SY1 (x = low half, y = high half), low 32 bits.
        def split(word): return ((word & 0xffff) ^ 0x8000) - 0x8000, (((word >> 16) & 0xffff) ^ 0x8000) - 0x8000
        (x0, y0), (x1, y1), (x2, y2) = (split(cpu.reg_read(r)) for r in (actors.UC_MIPS_REG_A0, actors.UC_MIPS_REG_A1, actors.UC_MIPS_REG_A2))
        cpu.reg_write(actors.UC_MIPS_REG_V0, (x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1) & 0xffffffff)
        cpu.reg_write(actors.UC_MIPS_REG_PC, cpu.reg_read(actors.UC_MIPS_REG_RA))

    def walkmesh(self, cpu, address, size, user):
        if actors.STUBS[address] == 'walkmesh':
            # The step 8007b814 / 8007bac0 are handed (a0 -> x, y, z); the stub returns the case's result.
            self.steps.append(list(struct.unpack('<3i', self.r(cpu.reg_read(actors.UC_MIPS_REG_A0), 12))))

    def entry(self, case, op):
        self.cpu.reg_write(UC_MIPS_REG_S2, 0); self.cpu.reg_write(UC_MIPS_REG_S3, 0)
        return 0x8008120c, 0x80081378

    def stub(self, cpu, address, size, user):
        super().stub(cpu, address, size, user)
        if address in EXTRA and EXTRA[address] == 'walkmesh': cpu.reg_write(actors.UC_MIPS_REG_V0, self.blocked & 0xffffffff)

    def prepare(self, case):
        m = case['motion']; self.steps = []; self.blocked = -1 if m['blocked'] else 0
        self.w(SETTLED, struct.pack('<I', m['settled'])); self.w(FREE_MOVE, struct.pack('<I', 0)); self.w(CONTROL_TICK, struct.pack('<I', m['tick']))
        # Walk layers: layer l's triangle table at TABLES + 0x100 * l (14-byte rows, material index at +0xc), materials after.
        materials = TABLES + 0x1000
        for layer in range(4):
            self.w(TRIANGLE_TABLES + 4 * layer, struct.pack('<I', TABLES + 0x100 * layer))
            self.w(TABLES + 0x100 * layer + 14 * m['triangle'] + 0xc, bytes([layer]))
        self.w(MATERIALS, struct.pack('<I', materials)); self.w(materials, struct.pack('<4I', *m['materials']))
        script = actors.ENTITIES
        self.w(script + 8, struct.pack('<4h', *([m['triangle']] * 4)))
        self.w(script + 0x14, struct.pack('<I', m['material'])); self.w(script + 0x74, bytes([0xff])); self.w(script + 0xe3, bytes([m['counter3']]))
        model = 0x80110000; self.w(model + 0xac, struct.pack('<I', (case['actors'][0]['speed'] & 0xfff) << 7))   # the rate 21 hands the model (80021bcc)
        self.w(0x800b2344, struct.pack('<hH', m['launch'], m['jump_animation']))
        model = 0x80110000; self.w(model + 4, struct.pack('<i', case['actors'][0]['position'][1])); self.w(model + 0x84, struct.pack('<h', m['ground'])); self.w(model + 0x82, struct.pack('<H', case['actors'][0]['model82']))
        self.w(script + 0x50, struct.pack('<3i', *m['normal'])); self.w(PUSH_SCALE, struct.pack('<h', m['push_scale'])); self.w(PUSH_HEADING, struct.pack('<H', m['push_heading'])); self.w(PARTY_SUSPENDED, bytes([m['suspended']]))
        # The field mecha module's slots (801e8670[n] = lui 801f - 0x7990; earlier handoffs wrote 801e8670): their root-motion words +0x128 / +0x130; 800af858 = 0 (frame start).
        self.w(0x800af858, struct.pack('<I', 0))
        for slot, (x, z) in enumerate(m.get('rig_words', [(0, 0)] * 8)):
            self.w(0x801e8670 + 4 * slot, struct.pack('<I', 0x80148000 + 0x200 * slot)); self.w(0x80148000 + 0x200 * slot + 0x128, struct.pack('<iii', x, 0, z))
        self.w(script + 0xf0, struct.pack('<i', m['fall'])); self.w(script + 0xf4, struct.pack('<hhh', m['scale'][0], 0x1000, m['scale'][1]))

    def collect(self, case, after):
        script = actors.ENTITIES
        after['motion'] = dict(material=struct.unpack('<I', self.r(script + 0x14, 4))[0], counter3=self.r(script + 0xe3, 1)[0], fall=struct.unpack('<i', self.r(script + 0xf0, 4))[0], steps=self.steps)


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 1000
    box = MotionSandbox(image); rng = random.Random(20261114); cases = []
    while len(cases) < count:
        entities = [base.random_entity(rng) for _ in range(actors.ACTOR_COUNT)]
        e = entities[0]
        e['flags0'] &= ~0x10001                         # moving actors
        if rng.random() < 0.5: e['flags0'] &= ~0x1000000
        for bit in (0x4000, 0x1800, 0x40000, 0x2000000, 0x400000):
            e['flags0'] = (e['flags0'] | bit) if rng.random() < 0.3 else (e['flags0'] & ~bit)
        e['flags0'] = (e['flags0'] | 0x800) if rng.random() < 0.25 else (e['flags0'] & ~0x800)   # jumping: the 800b2344 / 800b2346 pair
        if rng.random() < 0.25: e['flags0'] |= rng.choice([1, 0x10000, 0x10001])   # stopped: the +0xea animation branch
        e['flags4'] = rng.choice([0, 0, 0x8, 0x10, 0x1, 0x2, 0x4, 0x1000, 0x400, 0x200]) | rng.choice([0, 0x200000, 0x1000000]) | rng.choice([0, 0, 0x2000, 0x80000, 0x22000, 0x20000])
        e['flags12c'] = (e['flags12c'] & ~0xe000) | rng.randrange(8) << 13
        words = [actors.actor_words(rng) for _ in range(actors.ACTOR_COUNT)]
        for index, w in enumerate(words):
            w['object_flags'] = (0x200 | (rng.randrange(0x10000) & ~0xfc0) | (0x40 if rng.random() < 0.4 else 0)) if index == 0 else 0
            w['layer'] = rng.randrange(4); w['bounds'] = [0, 0, 0, 0]
        w = words[0]
        w['direction'][0] = rng.choice([rng.randrange(0x1000), rng.randrange(0x1000) | 0x8000])
        w['speed'] = rng.choice([0x100, 0x100, 0x80, 0x200, 0x40] + ([] if w['object_flags'] & 0x40 else [0x1000]))
        w['partner'] = rng.choice([0, 1, 2, 6, 0xff]); w['walk'] = rng.choice([0xff, 0xff, 3]); w['idle'] = rng.choice([0, 2])
        if rng.random() < 0.3:
            # A movement zone (17) around the actor: a quad in either winding, the actor inside or near an edge.
            e['flags12c'] |= 0x1000
            cx, cz = w['position'][0] >> 16, w['position'][2] >> 16; r = rng.choice([1, 2, 5, 40, 400])
            corners = [(cx - r, cz - r), (cx + r, cz - r), (cx + r, cz + r), (cx - r, cz + r)]
            if rng.random() < 0.5: corners.reverse()
            w['zone'] = [v + rng.randrange(-2, 3) for corner in corners for v in corner]
        else: e['flags12c'] &= ~0x1000
        if rng.random() < 0.5: w['motion40'] = [0, 0, 0]
        if rng.random() < 0.5: w['velocity'] = [0, 0, 0]
        w['model_speed'] = rng.choice([0, 0x40000, 0x20000, 0x80000])
        w['lift'] = rng.choice([0, 0, rng.randrange(-0x40000, 0x40000)])
        w['model82'] = rng.choice([0, 1, 0x40, 0x100])
        case = dict(code='a7', bitmap=bytes(0x80).hex(), entries=[[0] * 32 for _ in range(actors.ACTOR_COUNT)], party=[0xff, 0xff, 0xff], characters=[0, 1, 2],
                    ended=0, gears=0, controlled=rng.choice([0, 1]), change=0, idle_marks=0, held=0, field=0, windows=[(0, 0, 0)] * 4,
                    pad=rng.choice([0, 0x40, 0x1040]), alternate=0, view_heading=0, dialogues=[1, 1, 1, 1], in_gear=[0, 0, 0],
                    vars=bytes(0x800).hex(), entities=entities, actors=words,
                    motion=dict(settled=rng.choice([0, 1, 1]), tick=rng.choice([0, 1]), blocked=rng.random() < 0.2, triangle=rng.randrange(8),
                                materials=[rng.choice([0, 0, 0x100, 0x200000, 0x20000, 0x400000, 0x420000, rng.randrange(1 << 32), rng.choice([0x8000, 0x4000, 0xc000, 0x28000]) | rng.randrange(0x40) << 8]) for _ in range(4)],
                                normal=rng.choice([[0, -4096, 0], [rng.randrange(-4096, 4097), rng.randrange(-4096, 1), rng.randrange(-4096, 4097)], [rng.randrange(-300, 300), -4000, rng.randrange(-300, 300)]]),
                                launch=rng.choice([0, 0, 1]), jump_animation=rng.choice([3, 3, 7, 0xff]), ground=rng.choice([words[0]['position'][1] >> 16, rng.randrange(-2000, 2000)]),
                                push_scale=rng.choice([0x1000, 0x1000, 0x800, -0x1000, 0]), push_heading=rng.choice([0, 0, 0x400, rng.randrange(0x10000)]), suspended=rng.choice([0, 0, 0, 1]),
                                rig_words=[(rng.randrange(-0x200, 0x200), rng.randrange(-0x200, 0x200)) for _ in range(8)],
                                material=rng.randrange(1 << 32), counter3=rng.choice([0, 8, 9, 10, 0xff]), fall=rng.randrange(-0x10000, 0x10000), scale=[rng.choice([0x1000, 0x800, 0x2000]), rng.choice([0x1000, 0x800])]))
        case['after'] = box.run_case(case)
        cases.append(case)
    Path(out).write_text(json.dumps(cases))
    moved = sum(1 for case in cases if case['after']['motion']['steps'])
    print(f'{len(cases)} retail motion cases; {moved} walk')


if __name__ == '__main__':
    main()
