"""The PlayStation's geometry coprocessor (GTE, COP2) for the unicorn oracles, which have no COP2.

Every COP2 instruction of the loaded code (mtc2 / mfc2 / ctc2 / cfc2 / lwc2 / swc2 and the commands) is replaced by a nop
in memory and run here from the machine's code hook: at its own address, or, in a branch's delay slot, at the branch
(the delay slot runs whether the branch is taken or not; a delay-slot op that reads a register the branch writes is
refused). The registers, commands, saturation and flags follow the hardware as documented by psx-spx ("Geometry
Transformation Engine"), with the unsigned Newton-Raphson division of RTPS / RTPT.
Usage: gte = Gte(); gte.patch(cpu, start, end) for each code range; then gte.step(cpu, address) from the code hook.
"""
import struct
from unicorn.mips_const import UC_MIPS_REG_ZERO, UC_MIPS_REG_RA

P = lambda a: a & 0x1fffffff
UNR = [max(0, (0x40000 // (i + 0x100) + 1) // 2 - 0x101) for i in range(0x101)]
GPR = [UC_MIPS_REG_ZERO + i for i in range(32)]


def s16(v): v &= 0xffff; return v - 0x10000 if v & 0x8000 else v
def s32(v): v &= 0xffffffff; return v - (1 << 32) if v & 0x80000000 else v


class Gte:
    def __init__(self):
        self.d = [0] * 32; self.c = [0] * 32; self.ops = {}; self.count = 0; self.slot = None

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
            if w & (1 << 25): self.command(w & 0x1ffffff); return
            if rs == 0: self.gpr(cpu, rt, self.read(rd))
            elif rs == 2: self.gpr(cpu, rt, self.readc(rd))
            elif rs == 4: self.write(rd, cpu.reg_read(GPR[rt]))
            elif rs == 6: self.writec(rd, cpu.reg_read(GPR[rt]))
            else: raise AssertionError('COP2 %08x' % w)
            return
        base = (w >> 21) & 31; rt = (w >> 16) & 31; at = (cpu.reg_read(GPR[base]) + s16(w)) & 0xffffffff
        if op == 0x32: self.write(rt, struct.unpack('<I', cpu.mem_read(P(at), 4))[0])
        else: cpu.mem_write(P(at), struct.pack('<I', self.read(rt) & 0xffffffff))

    @staticmethod
    def gpr(cpu, r, v):
        if r: cpu.reg_write(GPR[r], v & 0xffffffff)

    # --- registers -----------------------------------------------------------------------------------------------
    def read(self, r):
        d = self.d
        if r in (1, 3, 5, 8, 9, 10, 11): return s16(d[r]) & 0xffffffff
        if r in (7, 16, 17, 18, 19): return d[r] & 0xffff
        if r == 15: return d[14]
        if r in (28, 29):
            c = lambda v: max(0, min(0x1f, s16(v) >> 7))
            return c(d[9]) | c(d[10]) << 5 | c(d[11]) << 10
        if r == 31:
            v = s32(d[30]); v = ~v if v < 0 else v; v &= 0xffffffff
            n = 0
            while n < 32 and not (v & (0x80000000 >> n)): n += 1
            return n
        return d[r] & 0xffffffff

    def write(self, r, v):
        v &= 0xffffffff; d = self.d
        if r == 15: d[12], d[13], d[14] = d[13], d[14], v; return
        if r == 28:
            d[9] = (v & 0x1f) << 7; d[10] = (v >> 5 & 0x1f) << 7; d[11] = (v >> 10 & 0x1f) << 7; d[28] = v; return
        if r in (29, 31): return
        d[r] = v

    def readc(self, r):
        c = self.c
        if r in (4, 12, 20, 26, 27, 29, 30): return s16(c[r]) & 0xffffffff
        if r == 31:
            f = c[31] & 0x7ffff000
            if f & 0x7f87e000: f |= 0x80000000
            return f
        return c[r] & 0xffffffff

    def writec(self, r, v):
        v &= 0xffffffff
        if r == 31: v &= 0x7ffff000
        self.c[r] = v

    # --- helpers -------------------------------------------------------------------------------------------------
    def m(self, which):
        c = self.c
        if which == 3: raise AssertionError('MVMVA with the garbage matrix')
        b = (0, 8, 16)[which]
        h = [s16(c[b]), s16(c[b] >> 16), s16(c[b + 1]), s16(c[b + 1] >> 16), s16(c[b + 2]), s16(c[b + 2] >> 16), s16(c[b + 3]), s16(c[b + 3] >> 16), s16(c[b + 4])]
        return [h[0:3], h[3:6], h[6:9]]

    def v(self, n):
        d = self.d
        if n == 3: return [s16(d[9]), s16(d[10]), s16(d[11])]
        return [s16(d[2 * n]), s16(d[2 * n] >> 16), s16(d[2 * n + 1])]

    def flag(self, bit): self.c[31] |= 1 << bit

    def mac(self, i, v, shift):
        # 44-bit overflow flags (positive 30..28, negative 27..25), then the shift into MAC1..3 (32 bits).
        if v >= 1 << 43: self.flag(31 - i)
        elif v < -(1 << 43): self.flag(28 - i)
        v = ((v + (1 << 43)) & ((1 << 44) - 1)) - (1 << 43)
        self.d[24 + i] = (v >> shift) & 0xffffffff
        return v >> shift

    def ir(self, i, v, lm, flagged=None):
        lo = 0 if lm else -0x8000
        r = max(lo, min(0x7fff, v))
        test = v if flagged is None else flagged
        if test < lo or test > 0x7fff: self.flag(25 - i)
        self.d[8 + i] = r & 0xffffffff
        return r

    def mac0(self, v):
        if v > 0x7fffffff: self.flag(16)
        elif v < -0x80000000: self.flag(15)
        self.d[24] = v & 0xffffffff
        return s32(v)

    def ir0(self, v):
        r = max(0, min(0x1000, v))
        if r != v: self.flag(12)
        self.d[8] = r; return r

    def push_sz(self, v):
        r = max(0, min(0xffff, v))
        if r != v: self.flag(18)
        self.d[16], self.d[17], self.d[18], self.d[19] = self.d[17], self.d[18], self.d[19], r

    def push_sxy(self, x, y):
        rx = max(-0x400, min(0x3ff, x)); ry = max(-0x400, min(0x3ff, y))
        if rx != x: self.flag(14)
        if ry != y: self.flag(13)
        self.d[12], self.d[13] = self.d[13], self.d[14]; self.d[14] = (rx & 0xffff) | (ry & 0xffff) << 16

    def push_color(self):
        out = []
        for i in range(3):
            v = s32(self.d[25 + i]) >> 4; r = max(0, min(0xff, v))
            if r != v: self.flag(21 - i)
            out.append(r)
        code = self.d[6] >> 24 & 0xff
        self.d[20], self.d[21] = self.d[21], self.d[22]; self.d[22] = out[0] | out[1] << 8 | out[2] << 16 | code << 24

    def divide(self, h, sz):
        if h >= sz * 2: self.flag(17); return 0x1ffff
        z = 0
        while z < 16 and not (sz & (0x8000 >> z)): z += 1
        n = h << z; d = sz << z
        u = UNR[(d - 0x7fc0) >> 7] + 0x101
        d = (0x2000080 - d * u) >> 8
        d = (0x0000080 + d * u) >> 8
        return min(0x1ffff, (n * d + 0x8000) >> 16)

    # --- commands ------------------------------------------------------------------------------------------------
    def command(self, cmd):
        num = cmd & 0x3f; sf = 12 if cmd & (1 << 19) else 0; lm = bool(cmd & (1 << 10))
        self.c[31] = 0
        if num == 0x01: self.rtp(0, sf, lm, True)
        elif num == 0x30:
            for n in range(3): self.rtp(n, sf, lm, n == 2)
        elif num == 0x06:
            d = self.d; xy = [(s16(d[12 + i]), s16(d[12 + i] >> 16)) for i in range(3)]
            self.mac0(xy[0][0] * xy[1][1] + xy[1][0] * xy[2][1] + xy[2][0] * xy[0][1] - xy[0][0] * xy[2][1] - xy[1][0] * xy[0][1] - xy[2][0] * xy[1][1])
        elif num == 0x2d:
            v = self.mac0(s16(self.c[29]) * (self.d[17] + self.d[18] + self.d[19])); self.otz(v)
        elif num == 0x2e:
            v = self.mac0(s16(self.c[30]) * (self.d[16] + self.d[17] + self.d[18] + self.d[19])); self.otz(v)
        elif num == 0x12:
            mx = cmd >> 17 & 3; vv = cmd >> 15 & 3; cv = cmd >> 13 & 3
            if cv == 2: raise AssertionError('MVMVA with the far colour vector (hardware bug) is not modelled')
            M = self.m(mx); V = self.v(vv); T = self.tv(cv)
            for i in range(3): self.ir(i + 1, self.mac(i + 1, (T[i] << 12) + sum(M[i][k] * V[k] for k in range(3)), sf), lm)
        elif num == 0x0c:
            d1, d2, d3 = s16(self.c[0]), s16(self.c[2]), s16(self.c[4]); i1, i2, i3 = self.v(3)
            for i, v in enumerate((i3 * d2 - i2 * d3, i1 * d3 - i3 * d1, i2 * d1 - i1 * d2)): self.ir(i + 1, self.mac(i + 1, v, sf), lm)
        elif num == 0x28:
            for i, v in enumerate(self.v(3)): self.ir(i + 1, self.mac(i + 1, v * v, sf), lm)
        elif num == 0x3d:
            i0 = s16(self.d[8])
            for i, v in enumerate(self.v(3)): self.ir(i + 1, self.mac(i + 1, i0 * v, sf), lm)
            self.push_color()
        elif num == 0x3e:
            i0 = s16(self.d[8])
            for i, v in enumerate(self.v(3)): self.ir(i + 1, self.mac(i + 1, (s32(self.d[25 + i]) << sf) + i0 * v, sf), lm)
            self.push_color()
        elif num in (0x1e, 0x20, 0x1b, 0x3f, 0x13, 0x16):
            for n in (range(3) if num in (0x20, 0x3f, 0x16) else (0,)):
                self.light(self.v(n), sf, lm)
                if num in (0x1b, 0x3f): self.color_mul(sf, lm)
                elif num in (0x13, 0x16): self.color_mul_shift(); self.depth(sf, lm)
                else: self.push_color()
        elif num == 0x1c: self.bk_lcm(sf, lm); self.color_mul(sf, lm)
        elif num == 0x14: self.bk_lcm(sf, lm); self.color_mul_shift(); self.depth(sf, lm)
        elif num == 0x10: self.rgb_shift(self.d[6]); self.depth(sf, lm)
        elif num == 0x2a:
            for _ in range(3): self.rgb_shift(self.d[20]); self.depth(sf, lm)
        elif num == 0x29: self.color_mul_shift(); self.depth(sf, lm)
        elif num == 0x11:
            for i, v in enumerate(self.v(3)): self.mac(i + 1, v << 12, 0)
            self.depth(sf, lm)
        else: raise AssertionError('GTE command %02x is not modelled' % num)
        f = self.c[31]
        if f & 0x7f87e000: self.c[31] = f | 0x80000000

    def otz(self, v):
        o = v >> 12; r = max(0, min(0xffff, o))
        if r != o: self.flag(18)
        self.d[7] = r

    def tv(self, cv):
        c = self.c
        if cv == 0: return [s32(c[5]), s32(c[6]), s32(c[7])]
        if cv == 1: return [s32(c[13]), s32(c[14]), s32(c[15])]
        return [0, 0, 0]

    def rtp(self, n, sf, lm, last):
        R = self.m(0); V = self.v(n); T = self.tv(0)
        macs = [self.mac(i + 1, (T[i] << 12) + sum(R[i][k] * V[k] for k in range(3)), sf) for i in range(3)]
        self.ir(1, macs[0], lm); self.ir(2, macs[1], lm)
        # IR3's flag is tested on MAC3 >> 12 whatever sf is (psx-spx: the RTP saturation quirk).
        raw = (T[2] << 12) + sum(R[2][k] * V[k] for k in range(3))
        self.ir(3, macs[2], lm, raw >> 12)
        self.push_sz(raw >> 12 if sf == 0 else macs[2])
        q = self.divide(self.c[26] & 0xffff, self.d[19])
        ofx, ofy = s32(self.c[24]), s32(self.c[25])
        x = self.mac0(ofx + s16(self.d[9]) * q) >> 16; y = self.mac0(ofy + s16(self.d[10]) * q) >> 16
        self.push_sxy(x, y)
        if last:
            v = self.mac0(s16(self.c[27]) * q + s32(self.c[28])); self.ir0(v >> 12)

    def light(self, V, sf, lm):
        L = self.m(1)
        for i in range(3): self.ir(i + 1, self.mac(i + 1, sum(L[i][k] * V[k] for k in range(3)), sf), lm)
        self.bk_lcm(sf, lm)

    def bk_lcm(self, sf, lm):
        C = self.m(2); B = self.tv(1); I = self.v(3)
        for i in range(3): self.ir(i + 1, self.mac(i + 1, (B[i] << 12) + sum(C[i][k] * I[k] for k in range(3)), sf), lm)

    def color_mul_shift(self):
        rgb = self.d[6]; I = self.v(3)
        for i in range(3): self.mac(i + 1, ((rgb >> (8 * i)) & 0xff) * I[i] << 4, 0)

    def color_mul(self, sf, lm):
        self.color_mul_shift()
        for i in range(3): self.ir(i + 1, self.mac(i + 1, s32(self.d[25 + i]), sf), lm)
        self.push_color()

    def rgb_shift(self, rgb):
        for i in range(3): self.mac(i + 1, ((rgb >> (8 * i)) & 0xff) << 16, 0)

    def depth(self, sf, lm):
        F = [s32(self.c[21]), s32(self.c[22]), s32(self.c[23])]; i0 = s16(self.d[8])
        macs = [s32(self.d[25 + i]) for i in range(3)]
        for i in range(3): self.ir(i + 1, self.mac(i + 1, (F[i] << 12) - macs[i], sf), False)
        for i in range(3): self.mac(i + 1, s16(self.d[9 + i]) * i0 + macs[i], 0)
        for i in range(3): self.ir(i + 1, self.mac(i + 1, s32(self.d[25 + i]), sf), lm)
        self.push_color()
