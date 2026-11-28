# SPDX-License-Identifier: AGPL-3.0-only
"""Shared MIPS sandbox for the battle overlay (directory 1 file 0x10, base 8006faf0) over the main executable.

Used by the length probes and the retail case generators of tests/battlefx. Unmapped reads/writes map a zero page
(recorded), BIOS vectors return, a break/syscall stops the run.
"""
import os, struct, sys
ROOT = os.path.abspath(os.path.join(os.path.dirname(os.path.abspath(__file__)), '../../..')); sys.path.insert(0, ROOT)
from unicorn import Uc, UcError, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED, UC_HOOK_INTR
from unicorn.mips_const import *
from oracle.xenogears_disc import XenogearsDisc, unpack

BASE = 0x8006faf0
RETURN = 0x80001000
DISCS = {1: os.environ.get('XENO_DISC1', '/home/virant/dev/wol/xeno/disc1.bin'), 2: os.environ.get('XENO_DISC2', '/home/virant/dev/wol/xeno/disc2.bin')}

with XenogearsDisc(DISCS[1]) as _disc:
    OVERLAY = unpack(_disc.file(38)); EXE = _disc.executable()
LOAD, SIZE = struct.unpack_from('<II', EXE, 24)


def word(address):
    if BASE <= address < BASE + len(OVERLAY): return struct.unpack_from('<I', OVERLAY, address - BASE)[0]
    return struct.unpack_from('<I', EXE, 2048 + address - LOAD)[0]


def byte(address):
    if BASE <= address < BASE + len(OVERLAY): return OVERLAY[address - BASE]
    return EXE[2048 + address - LOAD]


def table(address, count): return [word(address + 4 * i) for i in range(count)]


class Sandbox:
    def __init__(self):
        cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000)
        cpu.mem_map(0x1f800000, 0x10000)
        cpu.mem_write(LOAD & 0x1fffffff, EXE[2048:2048 + SIZE])
        cpu.mem_write(BASE & 0x1fffffff, OVERLAY)
        cpu.mem_write(RETURN & 0x1fffffff, struct.pack('<2I', 0, 0))
        # BIOS vectors and a null function pointer (a callback slot left 0) return to $ra.
        for bios in (0x0, 0xa0, 0xb0, 0xc0): cpu.mem_write(bios, struct.pack('<2I', 0x03e00008, 0))
        self.cpu = cpu
        self._gte_hooks()
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))
        self.scratch = bytes(cpu.mem_read(0x1f800000, 0x10000))

    # Kernel routines with COP2 code, run on the modelled coprocessor (tests/validate_battling_math.Gte; Unicorn has no
    # COP2): SquareRoot0 / VectorNormal(S) 80048c4c..80048e94, Square0 8004a414, OuterProduct12/0 8004a480..8004a530,
    # ApplyMatrixLV 8004947c, SetRotMatrix 80049efc, SetTransMatrix 80049f8c, RotTrans 8004a54c.
    GTE_RANGES = ((0x80048c4c, 0x80048e94), (0x8004a414, 0x8004a438), (0x8004a480, 0x8004a530), (0x8004947c, 0x800495e0),
                  (0x80049d9c, 0x80049dc0), (0x80049efc, 0x80049f28), (0x80049f8c, 0x80049fa8), (0x8004a54c, 0x8004a57c))

    def _gte_hooks(self):
        sys.path.insert(0, os.path.join(ROOT, 'tests'))
        from validate_battling_math import Gte

        class Translated(Gte):
            """The modelled coprocessor plus the translation vector TR (control 5..7) for MVMVA with cv = 0 (RotTrans)."""
            def __init__(self): super().__init__(); self.translation = [0, 0, 0]
            def write_control(self, register, value):
                if 5 <= register <= 7: self.translation[register - 5] = struct.unpack('<i', struct.pack('<I', value & 0xffffffff))[0]
                else: super().write_control(register, value)
            def read_control(self, register):
                if register == 31: return 0   # FLAG: RotTrans hands it to a scratch word no caller here reads
                return self.translation[register - 5] & 0xffffffff if 5 <= register <= 7 else super().read_control(register)
            def command(self, word):
                shift, matrix, vector, translation, positive = 12 * (word >> 19 & 1), word >> 17 & 3, word >> 15 & 3, word >> 13 & 3, bool(word >> 10 & 1)
                if (word & 0x3f) == 0x12 and translation == 0 and matrix == 0 and vector in (0, 3):
                    source = self.vector if vector == 0 else self.ir[1:]
                    for row in range(3):
                        total = self.translation[row] << 12
                        for column in range(3):
                            total += self.rotation[row * 3 + column] * source[column]
                            total = ((total + (1 << 43)) & ((1 << 44) - 1)) - (1 << 43)
                        self._store(row + 1, total, shift, positive)
                else: super().command(word)
        self.gte = Translated(); self.gte_words = {}
        for begin, end in self.GTE_RANGES:
            for address in range(begin, end, 4):
                w = word(address)
                if w >> 26 in (0x12, 0x32, 0x3a):
                    self.gte_words[address] = w
                    self.cpu.hook_add(UC_HOOK_CODE, self._coprocessor, begin=address, end=address)

    def _coprocessor(self, cpu, address, size, user):
        w, gte = self.gte_words[address], self.gte
        operation, target, register = w >> 26, UC_MIPS_REG_0 + (w >> 16 & 31), w >> 11 & 31
        if operation == 0x12:
            kind = w >> 21 & 31
            if w & 1 << 25: gte.command(w)
            elif kind == 0: cpu.reg_write(target, gte.read_data(register))
            elif kind == 2: cpu.reg_write(target, gte.read_control(register))
            elif kind == 4: gte.write_data(register, cpu.reg_read(target))
            elif kind == 6: gte.write_control(register, cpu.reg_read(target))
            else: raise NotImplementedError(f'COP2 {w:#x}')
        else:
            memory = (cpu.reg_read(UC_MIPS_REG_0 + (w >> 21 & 31)) + ((w & 0xffff) ^ 0x8000) - 0x8000) & 0x1fffffff
            if operation == 0x32: gte.write_data(w >> 16 & 31, struct.unpack('<I', cpu.mem_read(memory, 4))[0])
            else: cpu.mem_write(memory, struct.pack('<I', gte.read_data(w >> 16 & 31)))
        cpu.reg_write(UC_MIPS_REG_PC, address + 4)

    def reset(self):
        self.cpu.mem_write(0, self.snapshot); self.cpu.mem_write(0x1f800000, self.scratch)

    def w8(self, a, v): self.cpu.mem_write(a & 0x1fffffff, bytes([v & 0xff]))
    def w16(self, a, v): self.cpu.mem_write(a & 0x1fffffff, struct.pack('<H', v & 0xffff))
    def w32(self, a, v): self.cpu.mem_write(a & 0x1fffffff, struct.pack('<I', v & 0xffffffff))
    def write(self, a, data): self.cpu.mem_write(a & 0x1fffffff, bytes(data))
    def r8(self, a): return self.cpu.mem_read(a & 0x1fffffff, 1)[0]
    def r16(self, a): return struct.unpack('<H', self.cpu.mem_read(a & 0x1fffffff, 2))[0]
    def s16(self, a): return struct.unpack('<h', self.cpu.mem_read(a & 0x1fffffff, 2))[0]
    def r32(self, a): return struct.unpack('<I', self.cpu.mem_read(a & 0x1fffffff, 4))[0]
    def read(self, a, n): return bytes(self.cpu.mem_read(a & 0x1fffffff, n))

    HEAP = 0x80100000

    def heap_calls(self):
        """Stubs for the kernel heap: 80031bdc (allocate a0 bytes) returns zeroed memory from a bump area at 80100000;
        800320e8 (free) does nothing. Their own bookkeeping lives in boot-time state the sandbox does not have."""
        def allocate(box):
            size = (box.cpu.reg_read(UC_MIPS_REG_A0) + 15) & ~15
            box.write(box.heap, bytes(size)); box.cpu.reg_write(UC_MIPS_REG_V0, box.heap); box.heap += size
        return {0x80031bdc: allocate, 0x800320e8: lambda box: None}

    def run(self, start, stop=None, regs=None, limit=400000, calls=None):
        """Run from start until RETURN, or until stop(pc, visits) returns True. calls: {address: fn(sandbox)} stubs that
        return to $ra (fn may set $v0)."""
        cpu = self.cpu; self.heap = self.HEAP
        calls = {**self.heap_calls(), **(calls or {})}
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        for reg, value in (regs or {}).items(): cpu.reg_write(reg, value & 0xffffffff)
        visits = {}; state = dict(steps=0, stopped=None, error=None)
        def code(uc, address, size, data):
            state['steps'] += 1
            if calls and address in calls:
                calls[address](self)
                uc.reg_write(UC_MIPS_REG_PC, uc.reg_read(UC_MIPS_REG_RA)); return
            if stop is not None:
                visits[address] = visits.get(address, 0) + 1
                if stop(address, visits[address]): state['stopped'] = address; uc.emu_stop()
        mapped = []
        def unmapped(uc, access, address, size, value, data):
            page = address & ~0xfff
            try: uc.mem_map(page, 0x1000); mapped.append(page); return True
            except UcError: return False
        trap = [None]
        def interrupt(uc, number, data): trap[0] = uc.reg_read(UC_MIPS_REG_PC); uc.emu_stop()
        hooks = [cpu.hook_add(UC_HOOK_CODE, code), cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped), cpu.hook_add(UC_HOOK_INTR, interrupt)]
        address = start
        for attempt in range(64):
            trap[0] = None
            try: cpu.emu_start(address, RETURN, count=max(1, limit - state['steps']))
            except UcError as failure: state['error'] = f'{failure} at {cpu.reg_read(UC_MIPS_REG_PC):08x}'; break
            if state['stopped'] is not None or trap[0] is None: break
            address = trap[0] + 4; state['error'] = f'trap at {trap[0]:08x}'
        for h in hooks: cpu.hook_del(h)
        state['mapped'] = [f'{p:08x}' for p in mapped]
        for page in mapped: cpu.mem_unmap(page, 0x1000)
        state['pc'] = cpu.reg_read(UC_MIPS_REG_PC); state['returned'] = state['pc'] == RETURN and state['stopped'] is None
        if state['steps'] >= limit: state['error'] = state['error'] or 'step limit'
        return state
