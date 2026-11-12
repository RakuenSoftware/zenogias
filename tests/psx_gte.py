"""Running COP2 instructions under unicorn (which has no COP2) on the one GTE model, tests/fieldvm/psx_gte_full.py.

Every COP2 instruction of the loaded code (mtc2 / mfc2 / ctc2 / cfc2 / lwc2 / swc2 and the commands) is replaced by a nop
in memory and run on the model from the machine's code hook: at its own address, or, in a branch's delay slot, at the
branch (the delay slot runs whether the branch is taken or not; a delay-slot op that reads a register the branch writes is
refused).
Usage: gte = Gte(); gte.patch(cpu, start, end) for each code range; then gte.step(cpu, address) from the code hook.
"""
import struct
import sys
from pathlib import Path
from unicorn.mips_const import UC_MIPS_REG_ZERO
sys.path.insert(0, str(Path(__file__).resolve().parent / 'fieldvm'))
import psx_gte_full

P = lambda a: a & 0x1fffffff
GPR = [UC_MIPS_REG_ZERO + i for i in range(32)]


def s16(v): v &= 0xffff; return v - 0x10000 if v & 0x8000 else v
def s32(v): v &= 0xffffffff; return v - (1 << 32) if v & 0x80000000 else v


class Gte:
    def __init__(self):
        self.model = psx_gte_full.Gte(); self.ops = {}; self.count = 0; self.slot = None

    # --- code patching -------------------------------------------------------------------------------------------
    @staticmethod
    def is_cop2(w):
        op = w >> 26
        return op == 0x12 or op == 0x32 or op == 0x3a

    @staticmethod
    def is_branch(w):
        op = w >> 26
        if op == 0: return (w & 0x3f) in (8, 9)
        return op in (1, 2, 3, 4, 5, 6, 7)

    def patch(self, cpu, start, end):
        data = bytes(cpu.mem_read(P(start), end - start))
        for i in range(0, len(data) & ~3, 4):
            w = struct.unpack_from('<I', data, i)[0]
            if self.is_cop2(w):
                self.ops[start + i] = w; cpu.mem_write(P(start + i), b'\0\0\0\0')
        self.branches = None

    def step(self, cpu, address):
        """From the code hook, before <address> runs: its own op, or the op of the delay slot after a branch."""
        w = self.ops.get(address)
        if w is not None:
            # A delay slot's op already ran at its branch (unicorn still calls the hook for the slot).
            if self.slot == address: self.slot = None; return
            self.run(cpu, w); return
        w = self.ops.get(address + 4)
        if w is None: return
        b = struct.unpack('<I', cpu.mem_read(P(address), 4))[0]
        if not self.is_branch(b): return
        writes = {31} if (b >> 26) == 3 or ((b >> 26) == 1 and (b >> 16 & 0x1e) == 0x10) else ({(b >> 11) & 31} if (b >> 26) == 0 and (b & 0x3f) == 9 else set())
        if (w >> 26) in (0x32, 0x3a) and ((w >> 21) & 31) in writes or (w >> 26) == 0x12 and (w >> 21 & 31) in (4, 6) and ((w >> 16) & 31) in writes:
            raise AssertionError('GTE op %08x in the delay slot of %08x at %08x reads a register the branch writes' % (w, b, address))
        self.slot = address + 4
        self.run(cpu, w)

    def run(self, cpu, w):
        self.count += 1
        op = w >> 26
        if op == 0x12:
            rs = (w >> 21) & 31; rt = (w >> 16) & 31; rd = (w >> 11) & 31
            g = self.model
            if w & (1 << 25): g.command(w); return
            if rs == 0: self.gpr(cpu, rt, g.read_data(rd))
            elif rs == 2: self.gpr(cpu, rt, g.read_control(rd))
            elif rs == 4: g.write_data(rd, cpu.reg_read(GPR[rt]))
            elif rs == 6: g.write_control(rd, cpu.reg_read(GPR[rt]))
            else: raise AssertionError('COP2 %08x' % w)
            return
        base = (w >> 21) & 31; rt = (w >> 16) & 31; at = (cpu.reg_read(GPR[base]) + s16(w)) & 0xffffffff
        if op == 0x32: self.model.write_data(rt, struct.unpack('<I', cpu.mem_read(P(at), 4))[0])
        else: cpu.mem_write(P(at), struct.pack('<I', self.model.read_data(rt) & 0xffffffff))

    @staticmethod
    def gpr(cpu, r, v):
        if r: cpu.reg_write(GPR[r], v & 0xffffffff)
