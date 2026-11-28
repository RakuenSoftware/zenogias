# SPDX-License-Identifier: AGPL-3.0-only
"""Retail oracle for the battle camera (runtime/battle/BattleCamera.cs).

Runs the battle overlay's own camera routines (disc 1 file 38 at 8006faf0, with the main executable) in a MIPS sandbox:
800bc404(mask) (mode 1 + framing 800bc460) and the per-frame update 800bbab8 for a few frames, in camera modes 1
(framing), 2 (effect controllers 8006f99c / 8006f9ac), 3 (orbit 800d39ec) and 4 (no smoothing). Unicorn has no geometry
coprocessor: every COP2 move and command in the routines' code ranges is intercepted and carried out by the Gte class here
(RTPS with the hardware's unsigned Newton-Raphson division, MVMVA rotation x V0, SQR, OP, GPF, LZCS/LZCR, register
widths and IR saturation). Kernel routines run as MIPS code (RotMatrix 8004abbc, VectorNormal 80048d7c, OuterProduct12
8004a480, ApplyMatrix 80049cec, RotTransPers 8004a64c, SquareRoot0 80048c4c, Square0 8004a414, ratan2 8004b32c, sine
800523f0); the critical-section pair 8004960c / 800496ac returns.

GTE state as the battle sets it: SetGeomScreen(0x200) (8001be2c), the battle draw context's SetGeomOffset(0xa0, 0xa4)
(800b8288).
State: battle records 800c3eb0 + 0x1c*slot (+7 hidden, +8 mounted), sprite table 800ccb3c (drawings: +0/+4/+8 16.16
position, +0x36 height), 800c3688, 800c37c8, 800c3740 (angles), 800c3674 rate, goals 800d30a0/800d30a8, drawn eye/target
800d3354/800d335c, view 800d30b0/800d30b2/800d30b8, framing distance 800c3cdc, 80059454.

usage: retail_camera_cases.py disc1.bin out.json [cases]
"""
import json, random, struct, sys
from pathlib import Path
from unicorn import Uc, UC_ARCH_MIPS, UC_MODE_MIPS32, UC_MODE_LITTLE_ENDIAN, UC_HOOK_CODE, UC_HOOK_MEM_UNMAPPED
from unicorn.mips_const import UC_MIPS_REG_0, UC_MIPS_REG_SP, UC_MIPS_REG_RA, UC_MIPS_REG_PC, UC_MIPS_REG_A0

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from oracle.xenogears_disc import XenogearsDisc, unpack

BASE, RETURN = 0x8006faf0, 0x80001000
RECORDS, SPRITES, DRAWINGS = 0x800c3eb0, 0x800ccb3c, 0x80120000
FRAME, UPDATE, SET_MODE = 0x800bc404, 0x800bbab8, 0x800bc2f0
GTE_RANGES = ((0x80048c4c, 0x80048e94), (0x80049cec, 0x80049d40), (0x80049efc, 0x80049fb0), (0x8004a0bc, 0x8004a160), (0x8004a414, 0x8004a438),
              (0x8004a480, 0x8004a4d8), (0x8004a64c, 0x8004a678), (0x800bb844, 0x800bc460 + 0x650))
STUBS = (0x8004960c, 0x800496ac)


def s16(v): return ((v + 0x8000) & 0xffff) - 0x8000
def s32(v): return ((v + 0x80000000) & 0xffffffff) - 0x80000000


def unr_table():
    return [max(0, (0x40000 // (i + 0x100) + 1) // 2 - 0x101) for i in range(0x101)]


UNR = unr_table()


class Gte:
    def __init__(self):
        self.v = [0, 0, 0]; self.ir = [0, 0, 0, 0]; self.mac = [0, 0, 0, 0]; self.r = [0] * 9; self.tr = [0, 0, 0]
        self.ofx = 0xa0 << 16; self.ofy = 0xa4 << 16; self.h = 0x200; self.dqa = 0; self.dqb = 0
        self.sxy = [0, 0, 0]; self.sz = [0, 0, 0, 0]; self.lzcs = 0; self.flag = 0

    def write_data(self, reg, value):
        if reg == 0: self.v[0], self.v[1] = s16(value), s16(value >> 16)
        elif reg == 1: self.v[2] = s16(value)
        elif 8 <= reg <= 11: self.ir[reg - 8] = s16(value)
        elif 24 <= reg <= 27: self.mac[reg - 24] = s32(value)
        elif reg == 30: self.lzcs = s32(value)
        else: raise NotImplementedError(f'COP2 data register {reg} write')

    def read_data(self, reg):
        if reg == 0: return (self.v[0] & 0xffff) | (self.v[1] & 0xffff) << 16
        if reg == 1: return self.v[2] & 0xffffffff
        if 8 <= reg <= 11: return self.ir[reg - 8] & 0xffffffff
        if 12 <= reg <= 14: return self.sxy[reg - 12]
        if 16 <= reg <= 19: return self.sz[reg - 16]
        if 24 <= reg <= 27: return self.mac[reg - 24] & 0xffffffff
        if reg == 30: return self.lzcs & 0xffffffff
        if reg == 31:
            value = self.lzcs if self.lzcs >= 0 else ~self.lzcs
            return 32 - value.bit_length()
        raise NotImplementedError(f'COP2 data register {reg} read')

    def write_control(self, reg, value):
        if reg < 4: self.r[reg * 2], self.r[reg * 2 + 1] = s16(value), s16(value >> 16)
        elif reg == 4: self.r[8] = s16(value)
        elif 5 <= reg <= 7: self.tr[reg - 5] = s32(value)
        elif reg == 24: self.ofx = s32(value)
        elif reg == 25: self.ofy = s32(value)
        elif reg == 26: self.h = value & 0xffff
        elif reg == 27: self.dqa = s16(value)
        elif reg == 28: self.dqb = s32(value)
        else: raise NotImplementedError(f'COP2 control register {reg} write')

    def read_control(self, reg):
        if reg < 4: return (self.r[reg * 2] & 0xffff) | (self.r[reg * 2 + 1] & 0xffff) << 16
        if reg == 4: return self.r[8] & 0xffffffff
        if 5 <= reg <= 7: return self.tr[reg - 5] & 0xffffffff
        if reg == 26: return s16(self.h) & 0xffffffff   # H reads back sign-extended (hardware quirk)
        if reg == 31: return self.flag
        raise NotImplementedError(f'COP2 control register {reg} read')

    def store(self, index, value, shift, positive):
        value = s32(value >> shift); self.mac[index] = value
        self.ir[index] = max(0 if positive else -0x8000, min(0x7fff, value))

    def command(self, word):
        shift, matrix, vector, translation, positive, function = 12 * (word >> 19 & 1), word >> 17 & 3, word >> 15 & 3, word >> 13 & 3, bool(word >> 10 & 1), word & 0x3f
        ir = self.ir
        if function == 0x01:   # RTPS
            for row in range(3):
                total = (self.tr[row] << 12) + sum(self.r[row * 3 + k] * self.v[k] for k in range(3))
                self.store(row + 1, total, shift, positive)
            sz = max(0, min(0xffff, self.mac[3] if shift else self.mac[3] >> 12))
            self.sz = self.sz[1:] + [sz]
            if self.h < sz * 2:
                z = 0
                while z < 16 and not (sz << z) & 0x8000: z += 1
                n = self.h << z; d = sz << z
                u = UNR[(d - 0x7fc0) >> 7] + 0x101
                d = (0x2000080 - d * u) >> 8
                d = (0x0000080 + d * u) >> 8
                q = min(0x1ffff, (n * d + 0x8000) >> 16)
            else: q = 0x1ffff
            sx = max(-0x400, min(0x3ff, (self.ofx + ir[1] * q) >> 16)); sy = max(-0x400, min(0x3ff, (self.ofy + ir[2] * q) >> 16))
            self.sxy = [self.sxy[1], self.sxy[2], (sx & 0xffff) | (sy & 0xffff) << 16]
            self.mac[0] = s32(self.dqb + self.dqa * q); ir[0] = max(0, min(0x1000, self.mac[0] >> 12))
        elif function == 0x12:  # MVMVA rotation x V0, no translation
            if matrix != 0 or translation != 3 or vector != 0: raise NotImplementedError(f'MVMVA variant {word:#x}')
            for row in range(3): self.store(row + 1, sum(self.r[row * 3 + k] * self.v[k] for k in range(3)), shift, positive)
        elif function == 0x28:  # SQR
            for i in (1, 2, 3): self.store(i, ir[i] * ir[i], shift, positive)
        elif function == 0x0c:  # OP
            d1, d2, d3 = self.r[0], self.r[4], self.r[8]
            products = (d2 * ir[3] - d3 * ir[2], d3 * ir[1] - d1 * ir[3], d1 * ir[2] - d2 * ir[1])
            for i in (1, 2, 3): self.store(i, products[i - 1], shift, positive)
        elif function == 0x3d:  # GPF
            products = [ir[i] * ir[0] for i in (1, 2, 3)]
            for i in (1, 2, 3): self.store(i, products[i - 1], shift, positive)
        else: raise NotImplementedError(f'COP2 command {word:#x}')


class Sandbox:
    def __init__(self, image):
        with XenogearsDisc(image) as disc:
            overlay = unpack(disc.file(38)); exe = disc.executable()
        load, size = struct.unpack_from('<II', exe, 24)
        cpu = self.cpu = Uc(UC_ARCH_MIPS, UC_MODE_MIPS32 | UC_MODE_LITTLE_ENDIAN)
        cpu.mem_map(0, 0x200000); cpu.mem_map(0x1f800000, 0x10000)
        cpu.mem_write(load & 0x1fffffff, exe[2048:2048 + size]); cpu.mem_write(BASE & 0x1fffffff, overlay)
        self.snapshot = bytes(cpu.mem_read(0, 0x200000))
        self.gte = Gte(); self.words = {}
        def word(a): return struct.unpack('<I', self.snapshot[(a & 0x1fffffff):(a & 0x1fffffff) + 4])[0]
        for begin, end in GTE_RANGES:
            for a in range(begin, end, 4):
                w = word(a)
                if w >> 26 in (0x12, 0x32, 0x3a): self.words[a] = w
        def code(uc, address, size, data):
            if address in STUBS: uc.reg_write(UC_MIPS_REG_PC, uc.reg_read(UC_MIPS_REG_RA)); return
            w = self.words.get(address)
            if w is None: return
            g = self.gte; op = w >> 26; rt = UC_MIPS_REG_0 + (w >> 16 & 31); rd = w >> 11 & 31
            if op == 0x12:
                if w & 1 << 25: g.command(w)
                elif w >> 21 & 31 == 0: uc.reg_write(rt, g.read_data(rd))
                elif w >> 21 & 31 == 2: uc.reg_write(rt, g.read_control(rd))
                elif w >> 21 & 31 == 4: g.write_data(rd, uc.reg_read(rt))
                elif w >> 21 & 31 == 6: g.write_control(rd, uc.reg_read(rt))
                else: raise NotImplementedError(f'COP2 {w:#x}')
            else:
                memory = (uc.reg_read(UC_MIPS_REG_0 + (w >> 21 & 31)) + s16(w)) & 0x1fffffff
                if op == 0x32: g.write_data(w >> 16 & 31, struct.unpack('<I', uc.mem_read(memory, 4))[0])
                else: uc.mem_write(memory, struct.pack('<I', g.read_data(w >> 16 & 31)))
            uc.reg_write(UC_MIPS_REG_PC, address + 4)
        for a in list(self.words) + list(STUBS): cpu.hook_add(UC_HOOK_CODE, code, begin=a, end=a)
        def unmapped(uc, access, address, size, value, data):
            uc.mem_map(address & ~0xfff, 0x1000); return True
        cpu.hook_add(UC_HOOK_MEM_UNMAPPED, unmapped)

    def w(self, a, data): self.cpu.mem_write(a & 0x1fffffff, bytes(data))
    def r(self, a, n): return bytes(self.cpu.mem_read(a & 0x1fffffff, n))
    def h(self, a): return struct.unpack('<h', self.r(a, 2))[0]
    def i(self, a): return struct.unpack('<i', self.r(a, 4))[0]

    def call(self, entry, a0=0):
        cpu = self.cpu
        cpu.reg_write(UC_MIPS_REG_SP, 0x801ff000); cpu.reg_write(UC_MIPS_REG_RA, RETURN); cpu.reg_write(UC_MIPS_REG_A0, a0 & 0xffffffff)
        cpu.emu_start(entry, RETURN, count=400000)
        if cpu.reg_read(UC_MIPS_REG_PC) != RETURN: raise RuntimeError(f'{entry:08x} did not return')

    def camera(self):
        p = lambda a: [self.h(a), self.h(a + 2), self.h(a + 4)]
        return dict(eyeGoal=p(0x800d30a0), targetGoal=p(0x800d30a8), eye=p(0x800d3354), target=p(0x800d335c), distance=self.i(0x800c3cdc),
                    shared=self.h(0x80059454), mask=self.i(0x800c3678), mode=self.i(0x800c3cc0), smoothing=self.i(0x800c3cbc),
                    viewPitch=self.h(0x800d30b0), viewYaw=self.h(0x800d30b2), viewRange=self.i(0x800d30b8))

    def run(self, case):
        self.cpu.mem_write(0, self.snapshot); self.gte.__init__()
        for slot, s in enumerate(case['subjects']):
            self.w(RECORDS + slot * 0x1c + 7, bytes([int(s['hidden']), int(s['mounted'])]))
            pointer = DRAWINGS + slot * 0x100 if s['drawn'] else 0
            self.w(SPRITES + slot * 4, struct.pack('<I', pointer))
            if pointer:
                self.w(pointer, struct.pack('<3i', s['x'], s['y'], s['z'])); self.w(pointer + 0x36, struct.pack('<h', s['height']))
        self.w(0x800c3688, bytes([int(case['gearHeightsOff'])])); self.w(0x800c37c8, bytes([0]))
        self.w(0x800c3740, struct.pack('<3h', *case['angles'])); self.w(0x800c3674, struct.pack('<i', case['rate']))
        self.w(0x800d30a0, struct.pack('<3h', *case['eyeGoal'])); self.w(0x800d30a8, struct.pack('<3h', *case['targetGoal']))
        self.w(0x800d3354, struct.pack('<3h', *case['eye'])); self.w(0x800d335c, struct.pack('<3h', *case['target']))
        self.w(0x800c3680, bytes(8))   # no running controller effects
        self.w(0x800c3cbc, struct.pack('<i', 1)); self.w(0x800c3cc0, struct.pack('<i', 0)); self.w(0x800c3cdc, struct.pack('<i', case['distance']))
        mode = case['mode']
        if mode == 1: self.call(FRAME, case['mask'])
        else:
            self.call(SET_MODE, mode)
            if mode == 2:
                self.w(0x8006f99c, struct.pack('<3i', *case['eyeController'])); self.w(0x8006f9ac, struct.pack('<3i', *case['targetController']))
            if mode == 3:
                self.w(0x800d39ec, struct.pack('<I', DRAWINGS + 0xb00)); self.w(DRAWINGS + 0xb00, struct.pack('<3i', *case['orbit']))
                self.w(0x800c3738, struct.pack('<i', case['orbitDistance'])); self.w(0x800c373c, struct.pack('<h', case['orbitAngle']))
        frames = [self.camera()]
        for _ in range(case['frames']):
            self.call(UPDATE); frames.append(self.camera())
        return frames


def random_case(rng):
    spread = rng.choice([0x100, 0x400, 0x1000, 0x3000])
    subjects = []
    for slot in range(11):
        drawn = rng.random() < 0.8
        subjects.append(dict(drawn=drawn, hidden=rng.random() < 0.1, mounted=rng.random() < 0.3,
                             x=rng.randrange(-spread, spread) << 16 | rng.randrange(0x10000), y=rng.randrange(-spread // 4, spread // 8) << 16 | rng.randrange(0x10000),
                             z=rng.randrange(-spread, spread) << 16 | rng.randrange(0x10000), height=rng.randrange(0, 0x400)))
    point = lambda: [rng.randrange(-spread, spread), rng.randrange(-spread // 2, spread // 4), rng.randrange(-spread, spread)]
    mode = rng.choice([1, 1, 1, 1, 2, 3, 4])
    return dict(subjects=subjects, mask=rng.choice([-1, rng.randrange(1 << 11), 1 << rng.randrange(11), rng.randrange(1 << 16)]), mode=mode,
                gearHeightsOff=rng.random() < 0.2, angles=rng.choice([[0xc0, 0, 0], [0xc0, 0, 0], [rng.randrange(-0x400, 0x400), rng.randrange(-0x800, 0x800), rng.randrange(-0x100, 0x100)]]),
                rate=rng.choice([0x200, 0x200, 0x1000, rng.randrange(0, 0x1000)]), eyeGoal=point(), targetGoal=point(), eye=point(), target=point(),
                distance=rng.randrange(0, 0x2000), frames=rng.choice([1, 3, 12]),
                eyeController=[rng.randrange(-spread << 16, spread << 16) for _ in range(3)], targetController=[rng.randrange(-spread << 16, spread << 16) for _ in range(3)],
                orbit=[rng.randrange(-spread << 16, spread << 16) for _ in range(3)], orbitDistance=rng.randrange(0, 0x1000), orbitAngle=rng.randrange(-0x1000, 0x1000))


def main():
    image, out = sys.argv[1], sys.argv[2]
    count = int(sys.argv[3]) if len(sys.argv) > 3 else 1000
    rng = random.Random(0x5ca3)
    box = Sandbox(image); cases = []
    for _ in range(count):
        case = random_case(rng)
        case['frames_out'] = box.run(case)
        cases.append(case)
    Path(out).write_text(json.dumps(cases))
    print(f'RETAIL_CAMERA_CASES cases={len(cases)} modes={sorted(set(c["mode"] for c in cases))}')


if __name__ == '__main__':
    main()
