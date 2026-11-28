# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle scene shake (runtime/battle/BattleCamera.Shake.cs).

Runs the battle overlay's shake routines (disc 1 file 38 at 8006faf0, with the main executable) in the MIPS sandbox of
retail_camera_cases.py (its Gte carries out the GPF of 800b33f4): 800b3658(&{x, y, z}, ticks) (800b35c0 takes the running
task 800c3548 or makes one through 8001cd08, then the step 800b3358 once) and further steps 800b3358(task), with a new
800b3658 mid-way in some cases. The task allocator 8001cd08 returns a zeroed record; 8001cd6c / 8001cd74 (step and end
callback setters) return, the record's end callback (+0xc) is a stub that records the end (800b3588's 800c3548 = 0 is
done by the stub too). After each step: the offset 800c354c..800c3550, the amplitude +0x1c..+0x20, steps left +0x38,
and whether the task ended.

usage: retail_shake_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import UC_MIPS_REG_0, UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0, UC_MIPS_REG_A1, UC_MIPS_REG_V0

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from oracle.xenogears_disc import XenogearsDisc, unpack
from retail_camera_cases import Gte, s16

BASE, RETURN = 0x8006faf0, 0x80001000
START, STEP = 0x800b3658, 0x800b3358
TASK, VECTOR, END = 0x80120000, 0x80121000, 0x80001100
ALLOC, SET_STEP, SET_END = 0x8001cd08, 0x8001cd6c, 0x8001cd74


class Sandbox:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            overlay = unpack(disc.file(38)); exe = disc.executable()
        load, size = struct.unpack_from('<II', exe, 24)
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000)
        cpu.mem_write(load & 0x1fffffff, exe[2048:2048 + size]); cpu.mem_write(BASE & 0x1fffffff, overlay)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))
        self.gte = Gte(); self.ended = False
        words = {}
        for a in range(STEP, 0x800b36bc, 4):
            w = struct.unpack_from('<I', self.snapshot, a & 0x1fffffff)[0]
            if w >> 26 in (0x12, 0x32, 0x3a): words[a] = w
        def code(uc, address, size, data):
            ra = uc.reg_read(UC_MIPS_REG_RA)
            if address == ALLOC:
                uc.mem_write(TASK & 0x1fffffff, bytes(0x80)); uc.mem_write((TASK + 0xc) & 0x1fffffff, struct.pack('<I', END))
                uc.reg_write(UC_MIPS_REG_V0, TASK); uc.reg_write(UC_MIPS_REG_PC, ra); return
            if address in (SET_STEP, SET_END): uc.reg_write(UC_MIPS_REG_PC, ra); return
            if address == END:
                self.ended = True; uc.mem_write(0x000c3548, bytes(4)); uc.reg_write(UC_MIPS_REG_PC, ra); return
            w = words[address]; g = self.gte; op = w >> 26; rt = UC_MIPS_REG_0 + (w >> 16 & 31); rd = w >> 11 & 31
            if op == 0x12:
                if w & 1 << 25: g.command(w)
                elif w >> 21 & 31 == 0: uc.reg_write(rt, g.read_data(rd))
                elif w >> 21 & 31 == 4: g.write_data(rd, uc.reg_read(rt))
                else: raise NotImplementedError(f'COP2 {w:#x}')
            else:
                memory = (uc.reg_read(UC_MIPS_REG_0 + (w >> 21 & 31)) + s16(w)) & 0x1fffffff
                if op == 0x32: g.write_data(w >> 16 & 31, struct.unpack('<I', uc.mem_read(memory, 4))[0])
                else: uc.mem_write(memory, struct.pack('<I', g.read_data(w >> 16 & 31)))
            uc.reg_write(UC_MIPS_REG_PC, address + 4)
        for a in list(words) + [ALLOC, SET_STEP, SET_END, END]: cpu.hook_add(UC_HOOK_CODE, code, begin=a, end=a)

    def call(self, entry, a0=0, a1=0):
        cpu = self.cpu
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN)
        cpu.reg_write(UC_MIPS_REG_A0, a0 & 0xffffffff); cpu.reg_write(UC_MIPS_REG_A1, a1 & 0xffffffff)
        cpu.emu_start(entry, RETURN, count=100000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f'{entry:08x} did not return')

    def state(self):
        r = lambda a, n: bytes(self.cpu.mem_read(a & 0x1fffffff, n))
        return dict(offset=list(struct.unpack('<3h', r(0x800c354c, 6))), amplitude=list(struct.unpack('<3h', r(TASK + 0x1c, 6))),
                    left=struct.unpack('<i', r(TASK + 0x38, 4))[0], ended=self.ended)

    def run(self, case):
        self.cpu.mem_write(0, self.snapshot); self.gte.__init__(); self.ended = False
        out = []
        for op in case['ops']:
            if op['kind'] == 'start':
                if self.ended: self.ended = False
                self.cpu.mem_write(VECTOR & 0x1fffffff, struct.pack('<3h', *op['vector']))
                self.call(START, VECTOR, op['ticks'])
            else:
                if self.ended: out.append(self.state()); continue   # the task is gone: nothing steps
                self.call(STEP, TASK)
            out.append(self.state())
        return out


def random_case(rng):
    ops = []
    for _ in range(rng.choice([1, 1, 2, 3])):
        size = rng.choice([4, 0x20, 0x100, 0x2000, 0x7fff])
        vector = [rng.choice([0, rng.randrange(-size, size + 1)]) for _ in range(3)]
        if rng.random() < 0.25: vector = [0, 0, 0]
        ops.append(dict(kind='start', vector=vector, ticks=rng.choice([0, 1, 2, 5, 15, 30, rng.randrange(0, 0x80)])))
        ops += [dict(kind='step')] * rng.choice([3, 10, 40, 140])
    return dict(ops=ops)


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 1000
    rng = random.Random(0x5a4e)
    box = Sandbox(image); cases = []
    for _ in range(count):
        case = random_case(rng); case['states'] = box.run(case); cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'RETAIL_SHAKE_CASES cases={len(cases)} steps={sum(len(c["states"]) for c in cases)}')


if __name__ == '__main__':
    main()
