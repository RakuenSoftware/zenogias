# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the field's particle groups (FieldParticleGroups).

Runs the field overlay's particle code under unicorn over generated states: the group start 800a99a8 (templates at
800b02cc, its records built by 800a8eac), the stop 800a98e8 and the frame pass 800a9688 (birth 800aa6b4, update
800a9f18, draw 800a9b54 with RotTransPers4 8004a7bc), with every COP2 instruction of the executable and of the overlay's
particle code on the one GTE model (tests/psx_gte.py). Modelled besides: the heap (80031bdc hands out zeroed blocks from a
bump pointer, 800320e8 / 80032498 return) and the mecha module's 801e72cc (it writes the case's rig frame).
The state: the actors (800afb10, 0x5c a record: +0x2c the whole matrix, +0x4c the script entity with +0x20..+0x28 the
position, +0xf4 the scale, +0x108 the facing), the view 800afa64, the drawn view heading 800af98e and pitch 800b00b4, the
GTE screen (H, OFX, OFY; ZSF4 0x100 as InitGeom), the ordering-table shift 80050100 = 2 and table 800c426c, the draw
buffer 800adb08 (toggled each frame) and the kernel seed 8005a1fc. 800c268c = 1 keeps the pass's debug call out.
Each case starts groups and stops them at given frames and records after every pass: the seed, each group's use, actor,
bank copies (0x3c0 bytes) and particle records (0xc0 bytes each), and every packet linked (its record and entry).
The C# test (`FieldVmTests particles --cases=<file>`) runs the same script on FieldParticleGroups and compares them.

usage: retail_particle_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_V0, UC_MIPS_REG_S1
sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc, unpack
from psx_gte import Gte

P = lambda a: a & 0x1fffffff
OVERLAY, RET = 0x8006faf0, 0x80001000
TEMPLATES, ACTOR_TABLE, VIEW, HEADING, PITCH = 0x800b02cc, 0x800afb10, 0x800afa64, 0x800af98e, 0x800b00b4
BUFFER, SUSPENDED, DEBUG, OT_POINTER, OT_SHIFT, SEED = 0x800adb08, 0x800adb34, 0x800c268c, 0x800c426c, 0x80050100, 0x8005a1fc
GROUPS, OWNERS, IN_USE = 0x800c3918, 0x800b0108, 0x800b14b0
ACTORS, ENTITIES, OT, HEAP = 0x80100000, 0x80101000, 0x80110000, 0x80120000
START, STOP, FRAME, RESET, BUILD_ROT, SCALE = 0x800a99a8, 0x800a98e8, 0x800a9688, 0x800a9274, 0x8003f738, 0x80049dcc
LINK = 0x800a9e7c   # 800a9b54 after its entry is loaded (a1): s1 the record
ACTOR_COUNT = 4


class Machine:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            exe = disc.executable(); self.overlay = unpack(disc.file(36))
        load, size = struct.unpack_from('<II', exe, 24)
        c = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        c.mem_map(0, 0x200000); c.mem_map(0x1f800000, 0x10000)
        c.mem_write(P(load), exe[2048:2048 + size]); c.mem_write(P(OVERLAY), self.overlay)
        self.gte = Gte()
        self.gte.patch(c, 0x80040000, 0x8004d000); self.gte.patch(c, 0x8006fb00, 0x800ae2a0)
        self.stubs = {0x80031bdc: self.malloc, 0x800320e8: self.ret0, 0x80032498: self.ret0, 0x801e72cc: self.rig_frame}
        hooks = set(self.gte.ops) | {a - 4 for a in self.gte.ops} | set(self.stubs) | {LINK}
        for address in sorted(hooks): c.hook_add(UC_HOOK_CODE, self.code, begin=address, end=address)
        def unmapped(uc, access, address, size, value, data): uc.mem_map(address & ~0xfff, 0x1000); return True
        c.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)
        self.snapshot = bytes(c.mem_read(0, 0x200000))

    def code(self, m, address, size, user):
        if address in self.gte.ops or address + 4 in self.gte.ops: self.gte.step(m, address)
        if address == LINK:
            z = m.reg_read(UC_MIPS_REG_A1)
            if 1 <= z <= 0xfff: self.links.append((m.reg_read(UC_MIPS_REG_S1), z))
        f = self.stubs.get(address)
        if f is not None: f(m); m.reg_write(UC_MIPS_REG_PC, m.reg_read(UC_MIPS_REG_RA))

    def ret0(self, m): m.reg_write(UC_MIPS_REG_V0, 0)

    def malloc(self, m):
        size = (m.reg_read(UC_MIPS_REG_A0) + 15) & ~15
        self.w(self.heap, bytes(size)); m.reg_write(UC_MIPS_REG_V0, self.heap); self.heap += size

    def rig_frame(self, m):
        # 801e72cc(matrix, unused, slot, record): the case's frame of (slot, record).
        target, slot, record = m.reg_read(UC_MIPS_REG_A0), m.reg_read(UC_MIPS_REG_A2), m.reg_read(UC_MIPS_REG_A3)
        self.rig_calls.append([slot, record]); self.w(target, matrix_bytes(self.rig))

    def w(self, address, data): self.cpu.mem_write(P(address), bytes(data))
    def r(self, address, size): return bytes(self.cpu.mem_read(P(address), size))
    def word(self, address): return struct.unpack('<I', self.r(address, 4))[0]

    def call(self, address, *arguments):
        c = self.cpu
        for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), arguments): c.reg_write(register, value & 0xffffffff)
        c.reg_write(UC_MIPS_REG_SP, 0x801fe000); c.reg_write(UC_MIPS_REG_RA, RET); c.emu_start(address, RET, count=20_000_000)
        if c.reg_read(UC_MIPS_REG_PC) != RET: raise RuntimeError('%08x did not return (pc %08x)' % (address, c.reg_read(UC_MIPS_REG_PC)))
        return c.reg_read(UC_MIPS_REG_V0)

    def rotation(self, angles):
        # RotMatrix 8003f738 of the angles into a scratch matrix (translation left 0).
        self.w(0x80170000, struct.pack('<3h', *angles)); self.w(0x80170010, bytes(0x20)); self.call(BUILD_ROT, 0x80170000, 0x80170010)
        return self.r(0x80170010, 0x20)

    def run(self, case):
        c = self.cpu; c.mem_write(0, self.snapshot); self.gte.model.__init__(); self.heap = HEAP; self.rig_calls = []
        g = self.gte.model
        g.write_control(24, case['screen'][1] << 16); g.write_control(25, case['screen'][2] << 16); g.write_control(26, case['screen'][0])
        g.write_control(29, 0x155); g.write_control(30, 0x100)
        self.rig = case['rig']
        self.w(DEBUG, struct.pack('<I', 1)); self.w(SUSPENDED, struct.pack('<I', 0)); self.w(OT_SHIFT, struct.pack('<I', 2))
        self.w(OT_POINTER, struct.pack('<I', OT)); self.w(OT, bytes(0x4400))
        self.w(SEED, struct.pack('<I', case['seed'])); self.w(VIEW, matrix_bytes(case['view']))
        self.w(HEADING, struct.pack('<h', case['heading'])); self.w(PITCH, struct.pack('<i', case['pitch']))
        self.w(ACTOR_TABLE, struct.pack('<I', ACTORS))
        for index, actor in enumerate(case['actors']):
            record, entity = ACTORS + 0x5c * index, ENTITIES + 0x200 * index
            self.w(record + 0x2c, matrix_bytes(actor['whole'])); self.w(record + 0x4c, struct.pack('<I', entity))
            self.w(entity + 0x20, struct.pack('<3i', *actor['position'])); self.w(entity + 0xf4, struct.pack('<H', actor['scale'] & 0xffff))
            self.w(entity + 0x108, struct.pack('<H', actor['facing'] & 0xffff))
        self.call(RESET)
        frames = []
        events = {}
        for event in case['events']: events.setdefault(event['frame'], []).append(event)
        for frame in range(case['frames']):
            started = []
            for event in events.get(frame, []):
                if event['kind'] == 'start':
                    self.w(TEMPLATES, bytes.fromhex(event['templates'])); started.append(s32(self.call(START, event['actor'])))
                else: self.call(STOP, event['actor'], event['mode'])
            self.w(BUFFER, struct.pack('<I', frame & 1)); self.links = []
            self.call(FRAME)
            frames.append(self.state(started))
        case['retail'] = frames; case['rig_calls'] = self.rig_calls
        return case

    def state(self, started):
        groups = []; where = {}
        for group in range(64):
            if self.r(IN_USE + group, 1)[0] != 1: continue
            at = self.word(GROUPS + 4 * group); banks = self.r(at, 0x3c0); records = []
            for bank in range(8):
                count = struct.unpack_from('<h', banks, 0x78 * bank + 6)[0]
                if count <= 0: records.append(''); continue
                base = struct.unpack_from('<I', banks, 0x78 * bank + 0x2c)[0]
                for index in range(count): where[base + 0xc0 * index] = [group, bank, index]
                records.append(self.r(base, 0xc0 * count).hex())
            groups.append(dict(group=group, owner=struct.unpack('<h', self.r(OWNERS + 2 * group, 2))[0], banks=banks.hex(), records=records))
        return dict(seed=self.word(SEED), started=started, groups=groups, links=[where[record] + [z] for record, z in self.links])


def s32(v): v &= 0xffffffff; return v - (1 << 32) if v & 0x80000000 else v


def matrix_bytes(m): return struct.pack('<9h2x3i', *m[:9], *m[9:])


def from_bytes(data):
    values = struct.unpack('<9h2x3i', data); return list(values)


def templates(rng, machine):
    data = bytearray(0x3c0)
    banks = rng.sample(range(8), rng.choice((1, 1, 2, 3)))
    space = rng.choice((0, 0, 2, 3, 3, 1))   # one start's banks emit in one space (the field scripts' fe 8f mode)
    actor = rng.randrange(ACTOR_COUNT)
    for bank in range(8):
        b = 0x78 * bank
        struct.pack_into('<h', data, b + 0x50, 0x800); struct.pack_into('<h', data, b + 0x52, actor)
        if bank not in banks: continue
        def h(offset, value): struct.pack_into('<h', data, b + offset, value)
        h(2, rng.choice((0, 0, rng.randrange(1, 6)))); h(4, rng.choice((0x7fff, rng.randrange(1, 40), 0x80)))
        h(6, rng.randrange(1, 14)); struct.pack_into('<i', data, b + 8, rng.choice((0x8000, rng.randrange(-0x20000, 0x40000))))
        for offset, span in ((0xc, 300), (0xe, 300), (0x10, 300), (0x14, 1500), (0x16, 1500), (0x18, 1500)): h(offset, rng.randrange(-span, span))
        if rng.random() < 0.3: h(0x16, -1000)
        for offset in (0x1c, 0x1e, 0x20): h(offset, rng.choice((0, rng.randrange(-0x600, 0x600))))
        h(0x24, rng.choice((1, 1, 2, 3, 0))); h(0x26, rng.choice((0, rng.randrange(0, 0x200)))); h(0x28, rng.choice((0x100, rng.randrange(0, 0x400))))
        flags = rng.randrange(2) | rng.randrange(4) << 1 | space << 4 | rng.choice((0, 0, 0x40, 0x80)) | rng.randrange(4) << 8
        h(0x2a, flags)
        for k in range(16): h(0x30 + 2 * k, rng.choice((0, rng.randrange(-200, 200))))
        h(0x54, rng.randrange(21)); h(0x56, rng.randrange(0, 5)); h(0x58, rng.choice((1, 2, rng.randrange(1, 45))))
        for offset in (0x5a, 0x5c, 0x5e): h(offset, rng.choice((0x1c8, rng.randrange(0x40, 0x1000))))
        for offset in (0x62, 0x64, 0x66): h(offset, rng.choice((0x20, rng.randrange(-0x40, 0x80))))
        for offset in (0x6a, 0x6b, 0x6c): data[b + offset] = rng.randrange(256)
        for offset in (0x6e, 0x6f, 0x70): data[b + offset] = rng.randrange(-12, 12) & 0xff
        h(0x72, rng.randrange(4)); h(0x74, rng.randrange(20)); h(0x76, rng.randrange(0x1000))
    return data.hex(), actor


def case(rng, machine):
    view = from_bytes(machine.rotation([rng.randrange(-0x200, 0x200), rng.randrange(0x1000), rng.randrange(-0x80, 0x80)]))
    machine.w(0x80170040, struct.pack('<3i', 0x3000, 0x3000, 0x3000)); machine.call(SCALE, 0x80170010, 0x80170040)
    view = from_bytes(machine.r(0x80170010, 0x20))[:9] + [rng.randrange(-3000, 3000), rng.randrange(-3000, 3000), rng.randrange(12000, 40000)]
    actors = []
    for _ in range(ACTOR_COUNT):
        whole = from_bytes(machine.rotation([rng.randrange(0x1000) for _ in range(3)]))[:9] + [rng.randrange(-1500, 1500) for _ in range(3)]
        actors.append(dict(position=[rng.randrange(-1500, 1500) << 16 | rng.randrange(0x10000) for _ in range(3)], scale=rng.choice((0x1000, rng.randrange(0x400, 0x2000))),
                           facing=rng.randrange(0x10000), whole=whole))
    rig = from_bytes(machine.rotation([rng.randrange(0x1000) for _ in range(3)]))[:9] + [rng.randrange(-1500, 1500) for _ in range(3)]
    frames = rng.randrange(20, 60); events = []
    for _ in range(rng.choice((1, 1, 2, 3))):
        data, actor = templates(rng, machine)
        events.append(dict(kind='start', frame=rng.randrange(0, frames // 2), actor=actor, templates=data))
    if rng.random() < 0.4:
        events.append(dict(kind='stop', frame=rng.randrange(1, frames), actor=rng.choice([e['actor'] for e in events]), mode=rng.choice((0, 1))))
    events.sort(key=lambda e: e['frame'])
    return dict(seed=rng.randrange(1 << 32), view=view, heading=rng.randrange(-0x8000, 0x8000), pitch=rng.randrange(-0x200, 0x400),
                screen=[rng.choice((0x200, rng.randrange(0x100, 0x400))), 160, 112], actors=actors, rig=rig, frames=frames, events=events)


def main():
    image, out = sys.argv[1], sys.argv[2]; count = int(sys.argv[3]) if len(sys.argv) > 3 else 200
    machine = Machine(image); rng = random.Random(0x9a7)
    cases = []
    for _ in range(count):
        cases.append(machine.run(case(rng, machine)))
    Path(out).write_text(json.dumps(cases))
    frames = sum(len(c['retail']) for c in cases); links = sum(len(f['links']) for c in cases for f in c['retail'])
    print(f'particle cases: {len(cases)} cases, {frames} frames, {links} packets linked')


if __name__ == '__main__':
    main()
