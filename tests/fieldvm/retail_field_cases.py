"""Retail oracle for the field interpreter's own opcodes.

Runs the original handlers of the field overlay (disc 1 file 36, base 8006faf0; opcode table 800ae2a0) in a MIPS
sandbox (unicorn) over generated states and writes the before/after states as JSON cases. The C# test
(`FieldVmTests cases=<file>`) runs the same states through the runtime interpreter and compares every field.

Retail globals used: 800b0078 script entity, 800b06b8 field entity, 800afd1c actor, 800adc00 code, 800adbf8
script file (signedness bitmap), 800adbfc actor count, 800afb10 actor array (0x5c stride, +0x4c script entity),
800c3a68 variable bank, 8005a444 party actors, 800b00c0 yield, 800affec slot ended, 800afc7c run budget, dialogue
windows (four records at 800c26b0, stride 0x498: +0x3f4 flags, +0x3f6 closing, +0x3f8 age, +0x3fc state, +0x3fe owner,
+0x400 window actor), 800b2174 open mask, 80062590 party characters, 800b217c / 800b21d6 dialogue transition, dialogue
opener gates 800adb2c 800afd04 800c4268 800adb64 800adb70, 800af98c camera angle, 800adbf0 dialogue block.
Stubbed (the oracle supplies their results): 800286cc disc busy, 8009c154 portrait load, 8007f814 actor screen point
(GTE), 8007f8dc window initialiser (its arguments are recorded).

usage: retail_field_cases.py disc1.bin out.json
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UcError, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from asset_pipeline.xenogears_disc import XenogearsDisc, unpack

BASE, RETURN = 0x8006faf0, 0x80001000
SCRIPT_FILE, ACTORS, ENTITIES, VARS = 0x80180000, 0x80190000, 0x801a0000, 0x800c3a68
ACTOR_COUNT, START = 4, 0x200
WINDOWS, STUB, BLOCK = 0x800c26b0, 0x80170000, 0x80171000
WINDOW_FIELDS = (('flags', 0x3f4, 'H'), ('closing', 0x3f6, 'h'), ('age', 0x3f8, 'H'), ('state', 0x3fc, 'h'), ('owner', 0x3fe, 'h'), ('actor', 0x400, 'h'))
GATES = ((0x800adb2c, 'I'), (0x800afd04, 'I'), (0x800c4268, 'I'), (0x800adb64, 'I'), (0x800adb70, 'I'))


def words(*values): return b''.join(struct.pack('<I', v & 0xffffffff) for v in values)
# lui v0,0x8017; jr ra; lw v0,off(v0)
def returning(offset): return words(0x3c028017, 0x03e00008, 0x8c420000 | offset)
# 8007f814: *a1 = [STUB+8], *a2 = [STUB+12]
SCREEN = words(0x3c088017, 0x8d090008, 0xaca90000, 0x8d09000c, 0x03e00008, 0xacc90000)
# 8007f8dc: record a0..a3 and the seven stack arguments at STUB+0x20.., flag STUB+0x60 = 1
RECORD = words(0x3c088017, 0xad040020, 0xad050024, 0xad060028, 0xad07002c,
               *[w for k in range(7) for w in (0x8fa90010 + 4 * k, 0xad090030 + 4 * k)], 0x24090001, 0xad090060, 0x03e00008, 0)


class Sandbox:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            overlay = unpack(disc.file(36)); exe = disc.executable()
        load, size = struct.unpack_from('<II', exe, 24)
        self.table = [struct.unpack_from('<I', overlay, 0x800ae2a0 - BASE + 4 * i)[0] for i in range(256)]
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000); cpu.mem_map(0x1f800000, 0x10000)
        cpu.mem_write(load & 0x1fffffff, exe[2048:2048 + size]); cpu.mem_write(BASE & 0x1fffffff, overlay)
        for bios in (0xa0, 0xb0, 0xc0): cpu.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))
        def unmapped(uc, access, address, size, value, data):
            uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)

    def w(self, address, data): self.cpu.mem_write(address & 0x1fffffff, bytes(data))
    def r(self, address, size): return bytes(self.cpu.mem_read(address & 0x1fffffff, size))

    def run(self, case):
        cpu = self.cpu; cpu.mem_write(0, self.snapshot)
        header = bytearray(bytes.fromhex(case['bitmap'])) + struct.pack('<I', ACTOR_COUNT)
        for actor in range(ACTOR_COUNT):
            header += struct.pack('<32H', *case['entries'][actor])
        self.w(SCRIPT_FILE, header)
        code_base = SCRIPT_FILE + len(header)
        body = bytearray(0x400); code = bytes.fromhex(case['code']); body[START:START + len(code)] = code
        self.w(code_base, body)
        for address, value in ((0x800adbf8, SCRIPT_FILE), (0x800adc00, code_base), (0x800adbfc, ACTOR_COUNT), (0x800afb10, ACTORS),
                               (0x800b0078, ENTITIES), (0x800b06b8, ACTORS), (0x800afd1c, 0), (0x800b00c0, 0), (0x800affec, case['ended'])):
            self.w(address, struct.pack('<I', value))
        self.w(0x8005a444, struct.pack('<3I', *case['party']))
        self.w(0x800afe9c, struct.pack('<H', case['pad'])); self.w(0x800afc6c, struct.pack('<H', case['accumulated']))
        self.w(VARS, bytes.fromhex(case['vars']))
        for index, window in enumerate(case['windows']):
            for name, offset, kind in WINDOW_FIELDS: self.w(WINDOWS + index * 0x498 + offset, struct.pack('<' + kind, window[name]))
        self.w(0x800b2174, struct.pack('<H', case['mask']))
        for (address, kind), value in zip(GATES, case['gates']): self.w(address, struct.pack('<' + kind, value))
        self.w(0x800af98c, struct.pack('<h', case['camera']))
        self.w(STUB, words(case['disc'], case['portrait_load'], case['screen'][0], case['screen'][1]) + bytes(0x60))
        self.w(BLOCK, bytes.fromhex(case['block'])); self.w(0x800adbf0, struct.pack('<I', BLOCK))
        self.w(0x800286cc, returning(0)); self.w(0x8009c154, returning(4)); self.w(0x8007f814, SCREEN); self.w(0x8007f8dc, RECORD)
        self.w(0x80062590, struct.pack('<3I', *case['characters'])); self.w(0x800b217c, struct.pack('<I', case['transition'][0])); self.w(0x800b21d6, struct.pack('<H', case['transition'][1]))
        self.w(0x800afc7c, struct.pack('<I', 8))
        for actor, entity in enumerate(case['entities']):
            self.w(ACTORS + actor * 0x5c + 0x4c, struct.pack('<I', ENTITIES + actor * 0x200))
            self.write_entity(ENTITIES + actor * 0x200, entity)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(self.table[code[0]], RETURN, count=100000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f"handler for {code[0]:02x} did not return")
        return dict(vars=self.r(VARS, 0x800).hex(), entities=[self.read_entity(ENTITIES + a * 0x200) for a in range(ACTOR_COUNT)],
                    windows=[{name: struct.unpack('<' + kind, self.r(WINDOWS + i * 0x498 + offset, struct.calcsize(kind)))[0] for name, offset, kind in WINDOW_FIELDS} for i in range(4)],
                    mask=struct.unpack('<H', self.r(0x800b2174, 2))[0], opened=struct.unpack('<I', self.r(0x800c4268, 4))[0],
                    request=list(struct.unpack('<11i', self.r(STUB + 0x20, 44))) if struct.unpack('<I', self.r(STUB + 0x60, 4))[0] else None,
                    transition=[struct.unpack('<I', self.r(0x800b217c, 4))[0], struct.unpack('<H', self.r(0x800b21d6, 2))[0]], budget=struct.unpack('<I', self.r(0x800afc7c, 4))[0],
                    accumulated=struct.unpack('<H', self.r(0x800afc6c, 2))[0], yielded=struct.unpack('<I', self.r(0x800b00c0, 4))[0], ended=struct.unpack('<I', self.r(0x800affec, 4))[0])

    def write_entity(self, base, e):
        self.w(base, struct.pack('<I', e['flags0'])); self.w(base + 4, struct.pack('<I', e['flags4']))
        self.w(base + 0x78, struct.pack('<4H', *e['stack']))
        for i, s in enumerate(e['slots']):
            self.w(base + 0x8c + 8 * i, struct.pack('<HBBI', s['pc'], s['counter'], s['script'], s['flags']))
        self.w(base + 0xcc, struct.pack('<HBB', e['pc'], e['current'], e['waited']))
        self.w(base + 0x12c, struct.pack('<I', e['flags12c']))
        self.w(base + 0x80, struct.pack('<4B', e['portrait'], e['choice'], e['ww'], e['wh'])); self.w(base + 0x104, struct.pack('<2H', e['w104'], e['w106'])); self.w(base + 0x84, struct.pack('<I', e['wflags'])); self.w(base + 0x88, struct.pack('<hh', e['wx'], e['wy']))

    def read_entity(self, base):
        flags0, flags4 = struct.unpack('<2I', self.r(base, 8))
        stack = list(struct.unpack('<4H', self.r(base + 0x78, 8)))
        slots = []
        for i in range(8):
            pc, counter, script, flags = struct.unpack('<HBBI', self.r(base + 0x8c + 8 * i, 8))
            slots.append(dict(pc=pc, counter=counter, script=script, flags=flags))
        pc, current, waited = struct.unpack('<HBB', self.r(base + 0xcc, 4))
        flags12c, = struct.unpack('<I', self.r(base + 0x12c, 4))
        portrait, choice, ww, wh = struct.unpack('<4B', self.r(base + 0x80, 4)); w104, w106 = struct.unpack('<2H', self.r(base + 0x104, 4)); wflags, = struct.unpack('<I', self.r(base + 0x84, 4)); wx, wy = struct.unpack('<hh', self.r(base + 0x88, 4))
        return dict(flags0=flags0, flags4=flags4, stack=stack, slots=slots, pc=pc, current=current, waited=waited, flags12c=flags12c, w104=w104, w106=w106, portrait=portrait, choice=choice, ww=ww, wh=wh, wflags=wflags, wx=wx, wy=wy)


def no_placement3(value):
    # Placement 3 ((flags >> 4) & 3) makes 8009c5a8 read an unset stack word for x (8009ca64); the runtime rejects it.
    return value & ~0x10 if (value >> 4) & 3 == 3 else value


def random_window(rng):
    used = rng.random() < 0.5
    return dict(flags=rng.choice([0, 1, 0x81, 0xc1, rng.randrange(0x10000)]), closing=rng.choice([0, 0, 1]), age=rng.randrange(0, 20) if used else 0xffff,
                state=rng.randrange(1, 0x8000), owner=rng.choice([0, 1, 2, 3, -1]) if used else rng.choice([-1, 0]), actor=rng.randrange(ACTOR_COUNT))


def random_block(rng):
    # u32 last index, u16 offsets, then a (width, height) pair per message (8003373c / 80033760 read only those).
    count = 12
    block = bytearray(struct.pack('<I', count - 1)) + bytes(count * 2)
    for _ in range(count): block += bytes([rng.choice([1, 8, 0x14, 0x20, 0x30, rng.randrange(256)]), rng.choice([1, 2, 3, 4, rng.randrange(256)])])
    return bytes(block) + bytes(16)


def variable(rng):
    return rng.randrange(0, 0x400) * 2


def random_slot(rng, free_bias=0.5):
    priority = 0xf if rng.random() < free_bias else rng.randrange(0, 8)
    flags = rng.randrange(0, 1 << 16) | (rng.randrange(0, 3) << 16) | (priority << 18) | ((rng.random() < 0.2) << 22)
    return dict(pc=rng.randrange(0, 0x400), counter=rng.choice([0, 0, 1, 2, 5]), script=rng.choice([0xff, 0xff, rng.randrange(32)]), flags=flags)


def random_entity(rng):
    return dict(flags0=rng.randrange(1 << 32) & ~1, flags4=(0x100000 if rng.random() < 0.1 else 0) | rng.randrange(0, 0x800), stack=[rng.randrange(0x400) for _ in range(4)],
                slots=[random_slot(rng) for _ in range(8)], pc=START, current=rng.randrange(8), waited=rng.randrange(8),
                flags12c=rng.randrange(0, 4) << 6, w104=rng.randrange(0x10000), w106=rng.randrange(0x10000), portrait=rng.choice([0xff, 0xff, rng.randrange(256)]), choice=rng.randrange(256), ww=rng.choice([0, 0, rng.randrange(256)]), wh=rng.choice([0, 0, rng.randrange(256)]), wflags=no_placement3(rng.choice([0, rng.randrange(0x100), rng.randrange(1 << 32)])), wx=rng.choice([0, 0, rng.randrange(-0x8000, 0x8000)]), wy=rng.choice([0, 0, rng.randrange(-0x8000, 0x8000)]))


def instruction(rng, op):
    def u16(v): return struct.pack('<H', v & 0xffff)
    def operand(): return u16(rng.randrange(-0x8000, 0x8000)) if rng.random() < 0.5 else u16(variable(rng))
    if op == 0x02:
        control = rng.choice([0x00, 0x40, 0x80, 0xc0, 0x10]) | rng.randrange(0, 12)
        a = variable(rng) if control & 0x80 == 0 else rng.randrange(0x10000)
        b = variable(rng) if control & 0xc0 in (0x00, 0x80) else rng.randrange(0x10000)
        return bytes([op]) + u16(a) + u16(b) + bytes([control]) + u16(rng.randrange(0x400))
    if op in (0x01, 0x05): return bytes([op]) + u16(rng.randrange(0x400))
    if op == 0x06: return bytes([op]) + u16(rng.randrange(0x400)) + bytes(2)
    if op in (0x07, 0x08, 0x09): return bytes([op, rng.choice([0, 1, 2, 3, 0xff, 0xfe, 0xfb]), rng.randrange(256)])
    if op == 0x26: return bytes([op]) + (u16(0x8000 | rng.randrange(0, 8)) if rng.random() < 0.7 else u16(variable(rng)))
    if op in (0x36, 0x37, 0x3c, 0x3d): return bytes([op]) + u16(variable(rng))
    if op in (0x35, 0x38, 0x39, 0x3a, 0x3b, 0x3e, 0x3f, 0x40):
        flags = rng.choice([0x40, 0x00]) | rng.randrange(0, 0x40) | (rng.randrange(2) << 7)
        second = u16(rng.randrange(-0x8000, 0x8000)) if flags & 0x40 else u16(variable(rng))
        return bytes([op]) + u16(variable(rng)) + second + bytes([flags])
    if op in (0x41, 0x42): return bytes([op]) + u16(variable(rng)) + (u16(0x8000 | rng.randrange(0, 40)) if rng.random() < 0.7 else u16(variable(rng)))
    if op in (0x84, 0x85, 0x86): return bytes([op]) + (u16(0x8000 | rng.randrange(0, 0x8000)) if rng.random() < 0.7 else u16(variable(rng))) + u16(rng.randrange(0x400))
    if op in (0x00, 0x04, 0x0d, 0x13, 0xfd, 0xff, 0x2a, 0x2b, 0xcd, 0xce, 0xc6): return bytes([op])
    if op in (0x31, 0x32, 0xe2, 0xe3): return bytes([op]) + u16(rng.choice([1 << rng.randrange(16), rng.randrange(0x10000)])) + u16(rng.randrange(0x400))
    if op == 0x33: return bytes([op])
    if op == 0x1f: return bytes([op, rng.randrange(256)])
    if op == 0x20: return bytes([op]) + (u16(0x8000 | rng.randrange(0, 0x8000)) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0xcf: return bytes([op] + [rng.randrange(256) for _ in range(4)])
    if op == 0xd0: return bytes([op]) + b''.join(u16(0x8000 | rng.randrange(0, 0x8000)) if rng.random() < 0.6 else u16(variable(rng)) for _ in range(5))
    if op == 0xf4: return bytes([op, rng.choice([0, 0, 1, rng.randrange(256)])])
    if op == 0x9c: return bytes([op])
    if op in (0xd2, 0xf5): return bytes([op]) + u16(rng.randrange(0, 12)) + bytes([no_placement3(rng.choice([0, 0, rng.randrange(256), rng.choice([0x10, 0x20, 0x40, 0x04, 0x08, 0x02, 0x12, 0x22])]))])
    if op in (0xd4, 0xfc): return bytes([op, rng.choice([0, 1, 2, 3, 0xff, 0xfb])]) + u16(rng.randrange(0, 12)) + bytes([no_placement3(rng.choice([0, 0, rng.randrange(256), rng.choice([0x10, 0x20, 0x40, 0x04, 0x08, 0x02])]))])
    if op == 0x10d: return bytes([0xfe, 0x0d]) + (u16(0x8000 | rng.choice([0xfc, 0xfd, 0xfe, 0xff, rng.randrange(0x100), rng.randrange(0x8000)])) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0xd6: return bytes([op]) + (u16(0x8000 | rng.choice([0, 1, 2, 3, rng.randrange(0x8000)])) if rng.random() < 0.7 else u16(variable(rng)))
    if op == 0x107: return bytes([0xfe, 0x07, rng.choice([0, 1, 2, rng.randrange(256)])])
    raise ValueError(op)


OPCODES = [0x00, 0x01, 0x02, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0d, 0x13, 0x26, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x3b,
           0x3c, 0x3d, 0x3e, 0x3f, 0x40, 0x41, 0x42, 0x84, 0x85, 0x86, 0xfd, 0xff, 0x1f, 0x20, 0x2a, 0x2b, 0xcd, 0xce, 0xc6, 0x107, 0x31, 0x32, 0x33, 0xe2, 0xe3, 0xcf, 0xd0, 0xf4, 0x9c, 0x10d, 0xd6, 0xd2, 0xf5, 0xd4, 0xfc]


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 60
    box = Sandbox(image); rng = random.Random(20261111); cases = []
    for op in OPCODES:
        for _ in range(per):
            case = dict(code=instruction(rng, op).hex(), bitmap=bytes(rng.randrange(256) for _ in range(0x80)).hex(),
                        entries=[[rng.randrange(0x400) for _ in range(32)] for _ in range(ACTOR_COUNT)],
                        party=[rng.choice([0, 1, 2, 3, 0xff]) for _ in range(3)], pad=rng.choice([0, 1 << rng.randrange(16), rng.randrange(0x10000)]), accumulated=rng.choice([0, rng.randrange(0x10000)]), ended=rng.randrange(2),
                        vars=bytes(rng.randrange(256) for _ in range(0x800)).hex(), entities=[random_entity(rng) for _ in range(ACTOR_COUNT)],
                        windows=[random_window(rng) for _ in range(4)], mask=rng.randrange(0x10000),
                        gates=[rng.choice([0] * 6 + [1]), rng.choice([0] * 6 + [1]), rng.choice([0] * 5 + [1]), rng.choice([0xff] * 6 + [0]), rng.choice([0, 1])],
                        camera=rng.randrange(-0x8000, 0x8000), disc=rng.choice([0] * 5 + [1]), portrait_load=rng.choice([0] * 4 + [0xffffffff]),
                        screen=[rng.randrange(-40, 360), rng.randrange(-40, 260)], block=random_block(rng).hex(),
                        characters=[rng.choice([0, 1, 2, 5, 0xff, rng.randrange(256)]) for _ in range(3)], transition=[rng.randrange(4), rng.randrange(1, 16)])
            case['after'] = box.run(case)
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail cases for {len(OPCODES)} opcodes')


if __name__ == '__main__':
    main()
