# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the enemy AI interpreter.

Runs the battle overlay's own turn runner 800799c8(slot) (disc 1 file 38, base 8006faf0, with the main executable) in a
MIPS sandbox (unicorn) over generated battle states and short programs, and writes the before/after states as JSON
cases. `BattleVmTests aicases` builds the same states on the typed owners (XenoWorld, BattleState, CharacterState,
EnemyDecisions), runs `EnemyAiInterpreter` and compares every modelled cell.

Retail state written/read (addresses from the handlers, see runtime/combat/ai):
  entities 800ccce8 + slot*0x170 (12, the last the zero sentinel), placement rows 800c3eb4 + slot*0x1c (+0 row,
  +1 member, +3 placement byte), filled 800d2dcc + slot, mounted 800d32a1 + slot*8, AI memory 800d3400 + e*64 (program
  pointer +0, cells +10, words +20, bytes +30), contexts 800d2e5c (0x100), rand seed 8005a1fc, shared bank 8005a3a0,
  event bank [800d3278] + 0x394, route bytes [800d3364] + 0x140 + a*64 + b*8, forced actor 800d2dc0, damage packets
  800d2c54 + slot*4 / 800d2c88 + slot, formation rows 800d301c + i*4 (+0 count, +1 member mask).

usage: retail_ai_cases.py disc1.bin out.json [per-opcode]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

BASE, RETURN = 0x8006faf0, 0x80001000
ENT, PLACE, FILLED, MOUNT, AIMEM, CTX = 0x800ccce8, 0x800c3eb4, 0x800d2dcc, 0x800d32a1, 0x800d3400, 0x800d2e5c
SEED, SHARED, FORCED, DAMAGE, DAMAGE_TYPE, FORMATIONS = 0x8005a1fc, 0x8005a3a0, 0x800d2dc0, 0x800d2c54, 0x800d2c88, 0x800d301c
EVENT_POINTER, EVENT_STATE, ROUTE_POINTER, ROUTES, PROGRAM = 0x800d3278, 0x801c0000, 0x800d3364, 0x801c8000, 0x801d0000
RUNNER = 0x800799c8

# Entity cells the AI reaches (offset, width): the byte/word property tables 8006fb7c/8006fbdc where a typed owner
# exists, +7a commands, Gear HP/max +104/+108, drops +150..+155, gold +156.
BYTE_CELLS = [0x4, 0x56, 0xe0, 0xe3, 0x58, 0x59, 0x5a, 0x2d, 0x5b, 0x5c, 0x5e, 0x5f, 0x60, 0x13c, 0xb6, 0x140, 0x141, 0x142,
              0x150, 0x151, 0x152, 0x153, 0x154, 0x155]
WORD_CELLS = [0x4e, 0x4c, 0x7c, 0x7e, 0x80, 0x82, 0x84, 0x86, 0x88, 0x8a, 0x8c, 0x8e, 0x114, 0x116, 0x120, 0x122, 0x124, 0x126,
              0x128, 0x12a, 0x34, 0x36, 0x38, 0x7a, 0x156]
LONG_CELLS = [0x104, 0x108]
BYTE_SELECTORS = [0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13, 19, 20, 21, 22, 23]
WORD_SELECTORS = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23]


class Sandbox:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            overlay = unpack(disc.file(38)); exe = disc.executable()
        load, size = struct.unpack_from('<II', exe, 24)
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000); cpu.mem_map(0x1f800000, 0x10000)
        cpu.mem_write(load & 0x1fffffff, exe[2048:2048 + size]); cpu.mem_write(BASE & 0x1fffffff, overlay)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))
        def unmapped(uc, access, address, size, value, data):
            uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)

    def w(self, address, data): self.cpu.mem_write(address & 0x1fffffff, bytes(data))
    def r(self, address, size): return bytes(self.cpu.mem_read(address & 0x1fffffff, size))

    def load(self, case):
        self.cpu.mem_write(0, self.snapshot)
        for slot in range(12):
            base = ENT + slot * 0x170
            self.w(base, bytes(0x170))
            entity = case['entities'][slot] if slot < 11 else None
            if entity is None: continue
            for key, value in entity.items():
                offset = int(key, 16)
                width = 1 if offset in BYTE_CELLS else 2 if offset in WORD_CELLS else 4
                self.w(base + offset, value.to_bytes(width, 'little'))
        for slot in range(12):
            placement = case['placement'][slot]
            self.w(PLACE + slot * 0x1c, bytes([placement['row'], placement['member'], 0, placement['state'], int(placement['mounted'])]))
            self.w(FILLED + slot, bytes([int(case['entities'][slot] is not None) if slot < 11 else 0]))
            self.w(MOUNT + slot * 8, bytes([int(placement['mounted'])]))
        e = case['slot'] - 3
        memory = case['memory']
        block = struct.pack('<I', PROGRAM) + bytes(12) + struct.pack('<4I', *memory['cells']) + struct.pack('<8H', *memory['words']) + bytes(memory['bytes'])
        self.w(AIMEM + e * 64, block)
        self.w(PROGRAM, bytes.fromhex(case['code']) + bytes(64))
        self.w(CTX, bytes(0x100))
        self.w(SEED, struct.pack('<I', case['seed']))
        self.w(SHARED, struct.pack('<256H', *case['shared']))
        self.w(EVENT_POINTER, struct.pack('<I', EVENT_STATE)); self.w(EVENT_STATE + 0x394, struct.pack('<64h', *case['event']))
        self.w(ROUTE_POINTER, struct.pack('<I', ROUTES))
        for a in range(4):
            for b in range(4): self.w(ROUTES + 0x140 + a * 64 + b * 8, bytes([case['routes'][a][b]]))
        self.w(FORCED, bytes([case['forced']]))
        for slot in range(11):
            self.w(DAMAGE + slot * 4, struct.pack('<i', case['damage'][slot][0])); self.w(DAMAGE_TYPE + slot, bytes([case['damage'][slot][1]]))
        for index in range(32): self.w(FORMATIONS + index * 4, bytes(case['formations'][index]))

    def run(self, case):
        self.load(case)
        cpu = self.cpu
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN); cpu.reg_write(UC_MIPS_REG_A0, case['slot'])
        cpu.emu_start(RUNNER, RETURN, count=200000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError('runner did not return')
        return self.state(case)

    def state(self, case):
        e = case['slot'] - 3
        block = self.r(AIMEM + e * 64, 64)
        entities = []
        for slot in range(11):
            if case['entities'][slot] is None: entities.append(None); continue
            base = ENT + slot * 0x170; cells = {}
            for offset in BYTE_CELLS: cells[f'{offset:x}'] = self.r(base + offset, 1)[0]
            for offset in WORD_CELLS: cells[f'{offset:x}'] = struct.unpack('<H', self.r(base + offset, 2))[0]
            for offset in LONG_CELLS: cells[f'{offset:x}'] = struct.unpack('<I', self.r(base + offset, 4))[0]
            entities.append(cells)
        return dict(cells=list(struct.unpack_from('<4I', block, 0x10)), words=list(struct.unpack_from('<8H', block, 0x20)), bytes=list(block[0x30:0x40]),
                    contexts=self.r(CTX, 0x100).hex(), seed=struct.unpack('<I', self.r(SEED, 4))[0], shared=list(struct.unpack('<256H', self.r(SHARED, 0x200))),
                    event=list(struct.unpack('<64h', self.r(EVENT_STATE + 0x394, 128))), routes=[[self.r(ROUTES + 0x140 + a * 64 + b * 8, 1)[0] for b in range(4)] for a in range(4)],
                    forced=self.r(FORCED, 1)[0], damage=[[struct.unpack('<i', self.r(DAMAGE + s * 4, 4))[0], self.r(DAMAGE_TYPE + s, 1)[0]] for s in range(11)],
                    placement=[self.r(PLACE + s * 0x1c + 3, 1)[0] for s in range(11)], formations=[list(self.r(FORMATIONS + i * 4, 2)) for i in range(32)],
                    entities=entities)


def entity(rng, slot):
    cells = {}
    for offset in BYTE_CELLS: cells[f'{offset:x}'] = rng.randrange(256)
    for offset in WORD_CELLS: cells[f'{offset:x}'] = rng.randrange(0x10000)
    cells['7c'] = rng.choice([0, 0, 0, 0x8000, 0x4000, 0x2, 0x8002, rng.randrange(0x10000)])
    cells['84'] = rng.choice([0, 0, 0x20, rng.randrange(0x10000)])
    cells['4c'] = rng.choice([rng.randrange(0x10000), rng.randrange(100), 0])
    for offset in LONG_CELLS: cells[f'{offset:x}'] = rng.choice([rng.randrange(1 << 32), rng.randrange(5000)])
    return cells


def state(rng, code):
    party = rng.randrange(1, 4)
    slot = rng.randrange(3, 11)
    entities, placement = [], []
    for s in range(11):
        filled = s < party if s < 3 else (s == slot or rng.random() < 0.6)
        entities.append(entity(rng, s) if filled else None)
    for s in range(12):
        mounted = rng.random() < 0.3 if s < 11 and entities[s] is not None else False
        row = rng.randrange(8 if mounted else 4) if s < 11 and entities[s] is not None else rng.randrange(4)
        placement.append(dict(row=row, member=rng.randrange(3), state=rng.choice([0, 0, 0, 0x80, 1]) if s < 11 and entities[s] is not None else 0, mounted=mounted))
    def word():
        return rng.choice([rng.randrange(0x800), 1 << rng.randrange(11), 0, rng.randrange(0x10000), (1 << rng.randrange(3)) | (1 << rng.randrange(3, 11))])
    memory = dict(cells=[rng.choice([rng.randrange(1 << 32), rng.randrange(5000) << 4]) for _ in range(4)], words=[word() for _ in range(8)], bytes=[rng.randrange(256) for _ in range(16)])
    formations = [[rng.randrange(4), rng.randrange(8)] for _ in range(32)]
    return dict(code=code.hex(), slot=slot, entities=entities, placement=placement, memory=memory, seed=rng.randrange(1 << 32),
                shared=[rng.randrange(0x10000) for _ in range(256)], event=[rng.randrange(-0x8000, 0x8000) for _ in range(64)],
                routes=[[rng.choice([0, 1, rng.randrange(256)]) for _ in range(4)] for _ in range(4)], forced=rng.randrange(13),
                damage=[[rng.randrange(-1000, 1000), rng.randrange(8)] for _ in range(11)], formations=formations)


def operands(rng, op):
    any_ = lambda: rng.randrange(256)
    byte, word, cell = (lambda: rng.randrange(16)), (lambda: rng.randrange(8)), (lambda: rng.randrange(4))
    table = {
        0x01: lambda: (rng.randrange(8), any_(), any_()), 0x02: lambda: (rng.randrange(8), byte(), any_()),
        0x04: lambda: (byte(), any_(), any_()), 0x05: lambda: (word(), any_(), any_()), 0x06: lambda: (cell(), any_(), any_()),
        0x07: lambda: (any_(), any_(), any_()), 0x08: lambda: (byte(), any_(), any_()), 0x09: lambda: (byte(), any_(), any_()),
        0x0c: lambda: (byte(), rng.randrange(1, 256), any_()), 0x10: lambda: (word(), any_(), any_()), 0x11: lambda: (word(), any_(), any_()),
        0x26: lambda: (word(), word(), word()), 0x28: lambda: (rng.choice(BYTE_SELECTORS), any_(), any_()),
        0x29: lambda: (rng.choice(WORD_SELECTORS), any_(), any_()), 0x2a: lambda: (byte(), rng.choice(BYTE_SELECTORS), word()),
        0x2b: lambda: (byte(), rng.choice(BYTE_SELECTORS), word()), 0x2c: lambda: (word(), rng.choice(WORD_SELECTORS), word()),
        0x2d: lambda: (word(), rng.choice(WORD_SELECTORS), word()), 0x2e: lambda: (cell(), rng.choice([0, 1, 3]), word()),
        0x2f: lambda: (cell(), rng.randrange(2), word()), 0x30: lambda: (word(), any_(), any_()), 0x31: lambda: (word(), any_(), any_()),
        0x3a: lambda: (any_(), any_(), any_()), 0x3b: lambda: (any_(), any_(), any_()), 0x3c: lambda: (any_(), any_(), any_()),
        0x3d: lambda: (rng.randrange(7), any_(), any_()), 0x3e: lambda: (byte(), rng.choice([0, 1, 2, 7, 255, any_()]), any_()),
        0x52: lambda: (rng.randrange(7), word(), any_()), 0x54: lambda: (word(), rng.randrange(4), any_()),
        0x58: lambda: (byte(), any_(), any_()), 0x59: lambda: (byte(), any_(), any_()), 0x63: lambda: (rng.choice([0, 0x80, 1, 2, 0x81]), any_(), any_()),
        0x64: lambda: (word(), any_(), any_()), 0x65: lambda: (word(), rng.randrange(4), any_()), 0x66: lambda: (word(), rng.randrange(4), any_()),
        0x67: lambda: (word(), word(), any_()), 0x69: lambda: (any_(), any_(), any_()), 0x6b: lambda: (cell(), cell(), cell()),
        0x70: lambda: (rng.randrange(64), any_(), any_()), 0x71: lambda: (rng.randrange(9), rng.randrange(2), any_()),
        0x72: lambda: (rng.randrange(4), rng.randrange(4), rng.choice([0, 1, any_()])), 0x73: lambda: (word(), any_(), any_()),
        0x62: lambda: (any_(), any_(), any_()), 0x4f: lambda: (byte(), word(), any_()), 0x50: lambda: (byte(), word(), any_()),
    }
    for op_ in (0x40, 0x41, 0x43, 0x4a, 0x42, 0x44, 0x4b, 0x47, 0x48, 0x5a, 0x56): table[op_] = lambda: (word(), rng.randrange(2), any_())
    for op_ in (0x81, 0x83, 0x85, 0x8b, 0x8f): table[op_] = lambda: (byte(), any_(), any_())
    for op_ in (0x82, 0x84, 0x86, 0x8c, 0x90): table[op_] = lambda: (word(), any_(), any_())
    for op_ in (0x87, 0x89, 0x8d, 0x91): table[op_] = lambda: (byte(), byte(), any_())
    for op_ in (0x88, 0x8a, 0x8e, 0x92): table[op_] = lambda: (word(), word(), any_())
    for op_ in (0x93, 0x94): table[op_] = lambda: (cell(), cell(), any_())
    for op_ in (0x80, 0x9a, 0x9b): table[op_] = lambda: (any_(), any_(), any_())
    return table[op]()


COMMANDS = [0x01, 0x02, 0x04, 0x05, 0x06, 0x07, 0x08, 0x09, 0x0c, 0x10, 0x11, 0x26, 0x28, 0x29, 0x2a, 0x2b, 0x2c, 0x2d, 0x2e, 0x2f, 0x30, 0x31,
            0x3a, 0x3b, 0x3c, 0x3d, 0x3e, 0x40, 0x41, 0x42, 0x43, 0x44, 0x47, 0x48, 0x4a, 0x4b, 0x4f, 0x50, 0x52, 0x54, 0x56, 0x58, 0x59, 0x5a,
            0x62, 0x63, 0x64, 0x65, 0x66, 0x67, 0x69, 0x6b, 0x70, 0x71, 0x72, 0x73]
CLAUSES = [0x80, 0x81, 0x82, 0x83, 0x84, 0x85, 0x86, 0x87, 0x88, 0x89, 0x8a, 0x8b, 0x8c, 0x8d, 0x8e, 0x8f, 0x90, 0x91, 0x92, 0x93, 0x94, 0x9a, 0x9b]


def program(rng, op):
    ins = lambda o: bytes([o, *operands(rng, o)])
    if op in COMMANDS:
        # The command, a second one of the same opcode, then a context row so the cursor shows.
        return ins(op) + ins(op) + bytes([0x01, 0x00, 0x0e, 0x00, 0xfd, 0, 0, 0])
    if op == 0x99:  # OR mode: 99, two clauses, the group; a failed OR falls to the next group
        return bytes([0x99, 0, 0, 0]) + ins(rng.choice(CLAUSES[1:])) + ins(rng.choice(CLAUSES[1:])) + bytes([0x01, 0, 0x0e, 0, 0xfd, 0, 0, 0, 0x80, 0, 0, 0, 0x01, 0, 0x0c, 0, 0xfd, 0, 0, 0])
    # A clause (sometimes two, AND), its group, then an always-true group: the context row shows the outcome.
    head = ins(op) + (ins(rng.choice(CLAUSES)) if rng.random() < 0.3 else b'')
    return head + bytes([0x01, 0, 0x0e, 0, 0xfd, 0, 0, 0, 0x80, 0, 0, 0, 0x01, 0, 0x0c, 0, 0xfd, 0, 0, 0])


def main():
    image, out = sys.argv[1], sys.argv[2]
    per = int(sys.argv[3]) if len(sys.argv) > 3 else 80
    box = Sandbox(image); rng = random.Random(20261111); cases = []
    for op in COMMANDS + CLAUSES + [0x99]:
        for _ in range(per):
            case = state(rng, program(rng, op))
            case['op'] = op
            case['after'] = box.run(case)
            cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'{len(cases)} retail AI cases for {len(COMMANDS) + len(CLAUSES) + 1} opcodes')


if __name__ == '__main__':
    main()
