# SPDX-License-Identifier: AGPL-3.0-only
"""The geometry coprocessor's perspective transformation for the battle oracles: RTPS / RTPT (sf = 1, lm = 0) and AVSZ3 /
AVSZ4 on top of the sandbox's modelled coprocessor (rotation, translation, MVMVA), following the hardware: MAC1..3 =
TR << 12 + R * V >> 12, IR1..3 saturated to s16, SZ3 = MAC3 saturated to 0..ffffh pushed on the SZ FIFO, the unsigned
Newton-Raphson division of H by SZ3 (UNR table, 1ffffh when H >= 2 * SZ3), SX2 / SY2 = OF + IR * n >> 16 saturated to
-400h..3ffh pushed on the SXY FIFO, MAC0 = DQB + DQA * n, IR0 = MAC0 >> 12 saturated to 0..1000h, with their FLAG bits.
ProjectingSandbox runs RotTransPers (8004a64c), RotTransPers3 (8004a67c), RotTransPers4 (8004a73c / 8004a7bc) and
SetGeomOffset / SetGeomScreen on it."""
import os, struct, sys
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from sandbox import Sandbox, ROOT

UNR = [max(0, (0x40000 // (i + 0x100) + 1) // 2 - 0x101) for i in range(0x101)]


def s16(v): v &= 0xffff; return v - 0x10000 if v & 0x8000 else v
def s32(v): v &= 0xffffffff; return v - 0x100000000 if v & 0x80000000 else v


def divide(h, sz):
    """The GTE's unsigned Newton-Raphson division (h << 16) / sz, 1ffffh on overflow (FLAG bit 17)."""
    if h >= sz * 2: return 0x1ffff, True
    shift = 0
    while shift < 16 and not ((sz << shift) & 0x8000): shift += 1
    n, d = h << shift, sz << shift
    u = UNR[(d - 0x7fc0) >> 7] + 0x101
    d = (0x2000080 - d * u) >> 8
    d = (0x0000080 + d * u) >> 8
    return min(0x1ffff, (n * d + 0x8000) >> 16), False


class ProjectingSandbox(Sandbox):
    GTE_RANGES = Sandbox.GTE_RANGES + ((0x8004931c, 0x8004947c), (0x8004a64c, 0x8004a678), (0x8004a67c, 0x8004a6d0), (0x8004a73c, 0x8004a7b8), (0x8004a7bc, 0x8004a838))

    def _gte_hooks(self):
        super()._gte_hooks()
        base = type(self.gte)

        class Projecting(base):
            def __init__(self):
                super().__init__()
                self.v = [[0, 0, 0] for _ in range(3)]; self.sxy = [(0, 0)] * 3; self.sz = [0] * 4; self.otz = 0; self.flag = 0
                self.ofx = self.ofy = self.h = self.dqa = self.dqb = 0; self.zsf3 = 0x155; self.zsf4 = 0x100

            def write_data(self, register, value):
                if register in (0, 2, 4): self.v[register // 2][0], self.v[register // 2][1] = s16(value), s16(value >> 16); self.vector = self.v[0]
                elif register in (1, 3, 5): self.v[register // 2][2] = s16(value); self.vector = self.v[0]
                elif register == 7: self.otz = value & 0xffff
                elif 12 <= register <= 14: self.sxy[register - 12] = (s16(value), s16(value >> 16))
                elif register == 15: self.sxy = self.sxy[1:] + [(s16(value), s16(value >> 16))]
                elif 16 <= register <= 19: self.sz[register - 16] = value & 0xffff
                elif register == 24: self.mac[0] = s32(value)
                else: super().write_data(register, value)

            def read_data(self, register):
                if register in (0, 2, 4): x, y, _ = self.v[register // 2]; return (x & 0xffff) | (y & 0xffff) << 16
                if register in (1, 3, 5): return self.v[register // 2][2] & 0xffffffff
                if register == 7: return self.otz
                if 12 <= register <= 15: x, y = self.sxy[min(register - 12, 2)]; return (x & 0xffff) | (y & 0xffff) << 16
                if 16 <= register <= 19: return self.sz[register - 16]
                if register == 24: return self.mac[0] & 0xffffffff
                return super().read_data(register)

            def write_control(self, register, value):
                if register == 24: self.ofx = s32(value)
                elif register == 25: self.ofy = s32(value)
                elif register == 26: self.h = value & 0xffff
                elif register == 27: self.dqa = s16(value)
                elif register == 28: self.dqb = s32(value)
                elif register == 29: self.zsf3 = s16(value)
                elif register == 30: self.zsf4 = s16(value)
                elif register == 31: self.flag = value & 0x7ffff000
                else: super().write_control(register, value)

            def read_control(self, register):
                if register == 31:
                    f = self.flag & 0x7ffff000
                    return f | (0x80000000 if f & 0x7f87e000 else 0)
                if register == 26: return s16(self.h) & 0xffffffff
                return super().read_control(register)

            def _rtps(self, vector, last):
                mac = []
                for row in range(3):
                    total = (self.translation[row] << 12) + sum(self.rotation[row * 3 + k] * vector[k] for k in range(3))
                    mac.append(total >> 12)
                self.mac[1:4] = [s32(m) for m in mac]
                for i in range(3):
                    v = mac[i]
                    if v > 0x7fff or v < -0x8000: self.flag |= 1 << (24 - i)
                    self.ir[i + 1] = max(-0x8000, min(0x7fff, v))
                sz = mac[2]
                if sz > 0xffff or sz < 0: self.flag |= 1 << 18
                sz = max(0, min(0xffff, sz)); self.sz = self.sz[1:] + [sz]
                n, overflow = divide(self.h, sz)
                if overflow: self.flag |= 1 << 17
                x = (self.ofx + self.ir[1] * n) >> 16; y = (self.ofy + self.ir[2] * n) >> 16
                if not -0x400 <= x <= 0x3ff: self.flag |= 1 << 14
                if not -0x400 <= y <= 0x3ff: self.flag |= 1 << 13
                self.sxy = self.sxy[1:] + [(max(-0x400, min(0x3ff, x)), max(-0x400, min(0x3ff, y)))]
                if last:
                    m0 = self.dqb + self.dqa * n
                    if m0 > 0x7fffffff: self.flag |= 1 << 16
                    if m0 < -0x80000000: self.flag |= 1 << 15
                    self.mac[0] = s32(m0); i0 = m0 >> 12
                    if not 0 <= i0 <= 0x1000: self.flag |= 1 << 12
                    self.ir[0] = max(0, min(0x1000, i0))

            def command(self, word):
                function = word & 0x3f
                if function == 0x01: self.flag = 0; self._rtps(self.v[0], True)
                elif function == 0x30:
                    self.flag = 0
                    for k in range(3): self._rtps(self.v[k], k == 2)
                elif function in (0x2d, 0x2e):
                    self.flag = 0
                    zs = self.sz[1:] if function == 0x2d else self.sz
                    m0 = (self.zsf3 if function == 0x2d else self.zsf4) * sum(zs)
                    self.mac[0] = s32(m0); otz = m0 >> 12
                    if not 0 <= otz <= 0xffff: self.flag |= 1 << 18
                    self.otz = max(0, min(0xffff, otz))
                else: super().command(word)

        self.gte = Projecting()
