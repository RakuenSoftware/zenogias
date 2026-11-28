# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle event interpreter.

Runs one instruction the way the event overlay's interpreter 801e879c does (disc 1 file 3087 at 801e5000, with the
battle overlay and the main executable): slot selection 801e5768 on the actor state, the opcode's handler function
from the table 801e5030 with (actor, code + pc), then the returned length added to the running slot's cursor
(801e9314). Engine routines are stubbed: each call is recorded with its arguments (the C# host records the same
calls) and returns a value chosen by the case. Writes before/after states as JSON for `BattleVmTests eventcases`.

Event state S = [800d3278]: actor states S + actor*0x38, operand registers S+0x380, variables S+0x394, actor order
S+0x794, dialogue style S+0x7f6, halt +0x800, OP22 counter +0x801, sprite busy +0x804, banks +0x818, music +0x81e.

usage: retail_event_cases.py disc1.bin out.json [per-opcode]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_MEM_UNMAPPED, UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

BATTLE, EVENT, RETURN = 0x8006faf0, 0x801e5000, 0x80001000
S, HEADER, CODE, SCRATCH = 0x801c0000, 0x801b0000, 0x801b1000, 0x801a0000
EVENT_BANK, RESIDENT_BANK, CHOREO_TABLE = 0x801a8000, 0x801a8100, 0x801a8200
ACTORS = 4
STUBS = [0x801e6ce8, 0x800b39c0, 0x800aa384, 0x800b8d04, 0x800bfba0, 0x800aa320, 0x8001ac94, 0x800b3658, 0x801e9958, 0x80032e88, 0x801e9978,
         0x801e9ad4, 0x800320e8, 0x801e9b2c, 0x801e7de4, 0x80039f18, 0x8003a2e4, 0x80088490, 0x800baf48, 0x800883ac, 0x801e9430, 0x801e950c,
         0x801e9550, 0x801e95e4, 0x801e9694, 0x80085388, 0x801e9894, 0x800286cc, 0x801e9700, 0x801e9760, 0x8007ff14, 0x800800e8, 0x800b838c,
         0x8009c0e0, 0x800716d8]
GLOBALS = dict(camera=(0x800c3e4c, 1), haltedByScript=(0x800c3d44, 1), endRequested=(0x800d2fc4, 1), endByte=(0x800c48ea, 1), scriptedDefeat=(0x800c3d5c, 1),
               endResultOne=(0x800d2d50, 1), chainFormation=(0x8005947c, 1), chainEntry=(0x8005954c, 1), fieldReturn=(0x8005942c, 1),
               returnField=(0x8006f94e, 2), returnYaw=(0x8006f950, 2), returnEntry=(0x8006f952, 2), returnMode=(0x8006f954, 2),
               movieMode=(0x8004fe44, 1), movieFile=(0x8004fe45, 1), movieFlag=(0x8004fe46, 1), movieFade=(0x8004fe47, 1), movieRequest=(0x800d3338, 1), movieFrames=(0x80062514, 2))


class Sandbox:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            battle = unpack(disc.file(38)); exe = disc.executable(); event = disc.file(disc.dirs[32] - 1) if hasattr(disc, 'dirs') else disc.file(3087)
        load, size = struct.unpack_from('<II', exe, 24)
        self.table = [struct.unpack_from('<I', event, 0x30 + 4 * i)[0] for i in range(0x4c)]
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000); cpu.mem_map(0x1f800000, 0x10000)
        cpu.mem_write(load & 0x1fffffff, exe[2048:2048 + size]); cpu.mem_write(BATTLE & 0x1fffffff, battle); cpu.mem_write(EVENT & 0x1fffffff, event)
        # The handler functions the thunks call (jal in each thunk).
        import re
        self.handlers = {}
        for op, thunk in enumerate(self.table):
            for k in range(8):
                word = struct.unpack_from('<I', event, thunk - EVENT + 4 * k)[0]
                if word >> 26 == 3: self.handlers[op] = 0x80000000 | ((word & 0x3ffffff) << 2); break
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))
        self.calls = []; self.returns = {}
        def unmapped(uc, access, address, size, value, data):
            uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)
        def stub(uc, address, size, data):
            if address not in self.stubset: return
            a = [uc.reg_read(r) for r in (UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3)]
            sp = uc.reg_read(UC_MIPS_REG_SP)
            record = [address] + a
            if address == 0x800b39c0: record.append(struct.unpack('<I', bytes(uc.mem_read((sp + 0x10) & 0x1fffffff, 4)))[0])
            if address == 0x800b3658: record = [address, *struct.unpack('<3h', bytes(uc.mem_read(a[0] & 0x1fffffff, 6))), a[1]]
            self.calls.append(record)
            uc.reg_write(UC_MIPS_REG_V0, self.returns.get(address, 0))
            uc.reg_write(UC_MIPS_REG_PC, uc.reg_read(UC_MIPS_REG_RA))
        self.stubset = set(STUBS)
        cpu.hook_add(UC_HOOK_CODE, stub, begin=0x80000000, end=0x80200000)

    def w(self, address, data): self.cpu.mem_write(address & 0x1fffffff, bytes(data))
    def r(self, address, size): return bytes(self.cpu.mem_read(address & 0x1fffffff, size))

    def call(self, function, *args):
        cpu = self.cpu
        for register, value in zip((UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_A2, UC_MIPS_REG_A3), args): cpu.reg_write(register, value)
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.emu_start(function, RETURN, count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f'{function:08x} did not return')
        return cpu.reg_read(UC_MIPS_REG_V0)

    def run(self, case):
        self.cpu.mem_write(0, self.snapshot); self.calls = []
        self.returns = {0x801e6ce8: case['dialogue'], 0x801e9978: 0x1234, 0x80032e88: 0x5678}
        header = bytearray(0x44 + ACTORS * 16); struct.pack_into('<I', header, 0x40, ACTORS)
        for actor in range(ACTORS): struct.pack_into('<8H', header, 0x44 + actor * 16, *case['entries'][actor])
        self.w(HEADER, header); self.w(0x800d39d0, struct.pack('<I', HEADER))
        self.w(CODE, bytes.fromhex(case['code']))
        self.w(0x800d3278, struct.pack('<I', S)); self.w(S, bytes(0x900))
        for actor, a in enumerate(case['actors']):
            base = S + actor * 0x38
            self.w(base, struct.pack('<8H', *a['pc']) + bytes(a['priority']) + bytes(a['routine']) + bytes([a['current'], a['currentRoutine'], 0xff, a['requested'], a['portrait'], 0]) +
                   struct.pack('<hBB', a['waitTicks'], int(a['waiting']), 0) + bytes(2) + struct.pack('<II', a['resource'], a['handle']) + bytes([a['gearPhase'], int(a['bound'])]))
        self.w(S + 0x380, struct.pack('<8h', *case['operands'])); self.w(S + 0x390, struct.pack('<I', CODE))
        self.w(S + 0x394, struct.pack('<512h', *case['variables'])); self.w(S + 0x794, bytes(range(16)))
        self.w(S + 0x7f6, struct.pack('<5h', *case['style'])); self.w(S + 0x801, bytes([case['counter']]))
        self.w(S + 0x804, bytes(int(b) for b in case['busy'])); self.w(0x801e9c20, bytes(int(b) for b in case['started']))
        self.w(S + 0x818, struct.pack('<I', EVENT_BANK)); self.w(EVENT_BANK + 0x14, struct.pack('<H', 0x11))
        self.w(0x8006919c, struct.pack('<I', RESIDENT_BANK)); self.w(RESIDENT_BANK + 0x14, struct.pack('<H', 0x22))
        self.w(S + 0x81e, bytes([case['music']]))
        self.w(0x800d2d24, bytes(case['party'])); self.w(0x800c3eac, struct.pack('<I', SCRATCH))
        self.w(0x801e9c38, struct.pack('<I', CHOREO_TABLE)); self.w(CHOREO_TABLE, struct.pack('<64I', *[0x80100000 + 16 * i for i in range(64)]))
        for index in range(11): self.w(0x800d3368 + 4 * index, struct.pack('<I', SCRATCH + 0x100 + 0x40 * index))
        for name, (address, width) in GLOBALS.items(): self.w(address, case['globals'][name].to_bytes(width, 'little'))
        self.w(0x800c4000, bytes(16))
        for slot in range(11): self.w(0x800ccce8 + slot * 0x170 + 0x36, struct.pack('<H', case['entity36'][slot]))
        actor = case['actor']
        self.call(0x801e5768, S + actor * 0x38)
        current = self.r(S + actor * 0x38 + 0x20, 1)[0]
        pc = struct.unpack('<H', self.r(S + actor * 0x38 + 2 * current, 2))[0]
        op = self.r(CODE + pc, 1)[0]
        length = self.call(self.handlers[op], actor, CODE + pc) & 0xffff
        current = self.r(S + actor * 0x38 + 0x20, 1)[0]
        address = S + actor * 0x38 + 2 * current
        self.w(address, struct.pack('<H', (struct.unpack('<H', self.r(address, 2))[0] + length) & 0xffff))
        return self.state(case, length)

    def state(self, case, length):
        actors = []
        for actor in range(16):
            base = S + actor * 0x38; raw = self.r(base, 0x38)
            actors.append(dict(pc=list(struct.unpack_from('<8H', raw, 0)), priority=list(raw[0x10:0x18]), routine=list(raw[0x18:0x20]), current=raw[0x20], currentRoutine=raw[0x21],
                               requested=raw[0x23], portrait=raw[0x24], waitTicks=struct.unpack_from('<h', raw, 0x26)[0], waiting=raw[0x28], resource=struct.unpack_from('<I', raw, 0x2c)[0],
                               handle=struct.unpack_from('<I', raw, 0x30)[0], gearPhase=raw[0x34], bound=raw[0x35]))
        return dict(length=length, actors=actors, operands=list(struct.unpack('<8h', self.r(S + 0x380, 16))), variables=list(struct.unpack('<512h', self.r(S + 0x394, 0x400))),
                    style=list(struct.unpack('<5h', self.r(S + 0x7f6, 10))), halt=self.r(S + 0x800, 1)[0], counter=self.r(S + 0x801, 1)[0],
                    busy=list(self.r(S + 0x804, 16)), started=list(self.r(0x801e9c20, 16)), music=self.r(S + 0x81e, 1)[0],
                    damageTypes=list(self.r(0x800c4000, 16)), entity36=[struct.unpack('<H', self.r(0x800ccce8 + s * 0x170 + 0x36, 2))[0] for s in range(11)],
                    globals={name: int.from_bytes(self.r(address, width), 'little') for name, (address, width) in GLOBALS.items()}, calls=self.calls)


def word(rng, signed_literal=False):
    if rng.random() < 0.6: return 0x8000 | rng.randrange(0x8000)
    return rng.randrange(0x200) * 2


def instruction(rng, op, actors):
    w = lambda v: struct.pack('<H', v & 0xffff)
    participant = lambda: 0x8000 | rng.choice([rng.randrange(0x10), 0x10 + rng.randrange(3), 0x13 + rng.randrange(3)])
    gear = lambda: 0x8000 | (0xf3 + rng.randrange(4))
    if op == 0x00 or op in (0x1c, 0x1d, 0x20, 0x21, 0x22, 0x25, 0x37, 0x39, 0x42, 0x43, 0x44, 0x4a): return bytes([op])
    if op == 0x01: return bytes([op]) + w(rng.randrange(0x100))
    if op == 0x02:
        flags = rng.choice([0x40, 0xc0, 0x00, 0x80]) | rng.randrange(11)
        return bytes([op]) + w(rng.randrange(0x10000) if flags & 0x80 else rng.randrange(0x200) * 2) + w(rng.randrange(0x10000) if flags & 0x40 else rng.randrange(0x200) * 2) + bytes([flags]) + w(rng.randrange(0x100))
    if op in (0x03, 0x05): return bytes([op, rng.randrange(actors), (rng.randrange(8) << 5) | rng.randrange(8)])
    if op == 0x06:
        flags = rng.choice([0x40, 0x00, 0xc0])
        return bytes([op]) + w(rng.randrange(0x200) * 2) + w(rng.randrange(0x10000) if flags & 0x40 else rng.randrange(0x200) * 2) + bytes([flags])
    if op in (0x0d, 0x0e): return bytes([op]) + w(rng.randrange(0x200) * 2 + rng.randrange(2))
    if op == 0x18: return bytes([op]) + w(rng.randrange(40)) + bytes([rng.randrange(256)])
    if op == 0x1a: return bytes([op]) + b''.join(w(rng.choice([0x8000, word(rng)])) for _ in range(5))
    if op == 0x1b: return bytes([op, rng.choice([rng.randrange(0x10), 0xf3, 0xf4, 0xf5])])
    if op in (0x1e, 0x1f, 0x49, 0x2b): return bytes([op]) + w(word(rng))
    if op == 0x28: return bytes([op, rng.randrange(4), rng.randrange(256), rng.randrange(256), rng.randrange(256), rng.randrange(256)])
    if op in (0x23, 0x38): return bytes([op]) + w(gear()) + w(0x8000 | rng.randrange(0xf3, 0xf8)) + w(word(rng))
    if op == 0x24: return bytes([op]) + w(0x8000 | rng.choice([rng.randrange(16), 0xff])) + w(0x8000 | rng.randrange(6))
    if op in (0x2f, 0x48): return bytes([op]) + w(word(rng)) + w(word(rng))
    if op in (0x26, 0x27, 0x29, 0x31): return bytes([op]) + b''.join(w(word(rng)) for _ in range(4))
    if op == 0x41: return bytes([op]) + b''.join(w(word(rng)) for _ in range(3))
    if op in (0x2a, 0x35): return bytes([op]) + w(0x8000 | (0xf3 + rng.randrange(3))) + w(0x8000 | rng.randrange(20))
    if op in (0x36, 0x40): return bytes([op]) + w(0x8000 | (0xf3 + rng.randrange(3)))
    if op == 0x3a: return bytes([op]) + w(participant()) + w(word(rng))
    if op in (0x3b, 0x3c, 0x4b): return bytes([op]) + w(participant())
    if op in (0x3e, 0x3f): return bytes([op]) + w(participant()) + b''.join(w(word(rng)) for _ in range(3))
    if op == 0x45: return bytes([op]) + w(participant()) + w(participant()) + w(word(rng)) + w(word(rng))
    if op == 0x46: return bytes([op]) + w(participant()) + w(participant()) + w(word(rng))
    raise ValueError(op)


OPCODES = [0x00, 0x01, 0x02, 0x03, 0x05, 0x06, 0x0d, 0x0e, 0x18, 0x1a, 0x1b, 0x1c, 0x1d, 0x1e, 0x1f, 0x20, 0x21, 0x22, 0x23, 0x24, 0x25, 0x26, 0x27, 0x28,
           0x29, 0x2a, 0x2b, 0x2f, 0x31, 0x35, 0x36, 0x37, 0x38, 0x39, 0x3a, 0x3b, 0x3c, 0x3e, 0x3f, 0x40, 0x41, 0x42, 0x43, 0x44, 0x45, 0x46, 0x48, 0x49,
           0x4a, 0x4b]


def case(rng, op):
    actor = rng.randrange(ACTORS)
    pc = rng.randrange(0x10, 0xc0)
    code = bytearray(rng.randrange(256) for _ in range(0x100))
    ins = instruction(rng, op, ACTORS); code[pc:pc + len(ins)] = ins
    actors = []
    for index in range(16):
        priority = [rng.choice([0xff, 0xff, rng.randrange(8)]) for _ in range(8)]
        if index == actor: priority = [0xff] * 8; priority[rng.randrange(8)] = rng.randrange(8)
        pcs = [rng.randrange(0x100) for _ in range(8)]
        if index == actor: pcs = [pc] * 8
        waiting = rng.random() < 0.4
        actors.append(dict(pc=pcs, priority=priority, routine=[rng.choice([0xff, rng.randrange(8)]) for _ in range(8)], current=rng.randrange(8), currentRoutine=rng.randrange(8),
                           requested=rng.choice([0xff, rng.randrange(8)]), portrait=rng.randrange(256), waitTicks=rng.choice([0, 0, rng.randrange(1, 20)]) if waiting else 0, waiting=waiting,
                           resource=rng.randrange(1 << 32), handle=rng.randrange(1 << 32), gearPhase=rng.choice([0, 1, 2]), bound=rng.random() < 0.5))
    return dict(op=op, actor=actor, code=code.hex(), entries=[[rng.randrange(0x100) for _ in range(8)] for _ in range(ACTORS)], actors=actors,
                operands=[rng.randrange(-0x8000, 0x8000) for _ in range(8)], variables=[rng.randrange(-0x8000, 0x8000) for _ in range(512)],
                style=[rng.randrange(-0x8000, 0x8000) for _ in range(5)], counter=rng.choice([0, 0, 1, 2]), busy=[rng.random() < 0.3 for _ in range(16)],
                started=[rng.random() < 0.4 for _ in range(16)], music=rng.randrange(256), party=[rng.choice([0, 1, 2, 3, 4, 0xff]) for _ in range(3)],
                dialogue=rng.randrange(2), entity36=[rng.randrange(0x10000) for _ in range(11)], globals=initial_globals(rng))


FLAGS = ('haltedByScript', 'endRequested', 'endByte', 'scriptedDefeat', 'endResultOne', 'chainFormation', 'chainEntry', 'movieRequest')


def initial_globals(rng):
    values = {name: rng.randrange(1 << (8 * width)) for name, (_, width) in GLOBALS.items()}
    for name in FLAGS: values[name] = 0
    values['camera'] = rng.choice([1, 2]); values['fieldReturn'] = rng.choice([0, 1])
    return values


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 60
    box = Sandbox(image); rng = random.Random(20261111); cases = []
    for op in OPCODES:
        for _ in range(per):
            c = case(rng, op); c['after'] = box.run(c); cases.append(c)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail event cases for {len(OPCODES)} opcodes')


if __name__ == '__main__':
    main()
