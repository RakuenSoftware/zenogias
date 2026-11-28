# SPDX-License-Identifier: AGPL-3.0-only
"""A PlayStation geometry coprocessor model for the field sandboxes: all data and control registers, MVMVA in every
form, RTPS / RTPT (with the unsigned Newton-Raphson division), SQR, OP, GPF. Follows the hardware documentation
(psx-spx): 44-bit MAC sums, IR saturation (lm), SZ/SXY FIFOs, OFX/OFY 16.16 offsets, H, DQA/DQB.
"""


def s16(value):
    return ((value + 0x8000) & 0xffff) - 0x8000


def s32(value):
    return ((value + 0x80000000) & 0xffffffff) - 0x80000000


UNR = [max(0, (0x40000 // (index + 0x100) + 1) // 2 - 0x101) for index in range(0x101)]


def wrap44(value):
    return ((value + (1 << 43)) & ((1 << 44) - 1)) - (1 << 43)


class FullGte:
    def __init__(self):
        self.v = [[0, 0, 0] for _ in range(3)]
        self.rgbc = 0; self.otz = 0
        self.ir = [0, 0, 0, 0]; self.mac = [0, 0, 0, 0]
        self.sxy = [0, 0, 0]; self.sz = [0, 0, 0, 0]
        self.res1 = 0; self.lzcs = 0
        self.rt = [0] * 9; self.tr = [0, 0, 0]
        self.llm = [0] * 9; self.bk = [0, 0, 0]; self.lcm = [0] * 9; self.fc = [0, 0, 0]
        self.ofx = 0; self.ofy = 0; self.h = 0; self.dqa = 0; self.dqb = 0; self.zsf3 = 0; self.zsf4 = 0; self.flag = 0

    # -- registers --------------------------------------------------------------------------------------------------
    def write_data(self, r, value):
        value &= 0xffffffff
        if r in (0, 2, 4): self.v[r // 2][0], self.v[r // 2][1] = s16(value), s16(value >> 16)
        elif r in (1, 3, 5): self.v[r // 2][2] = s16(value)
        elif r == 6: self.rgbc = value
        elif r == 7: self.otz = value & 0xffff
        elif 8 <= r <= 11: self.ir[r - 8] = s16(value)
        elif 12 <= r <= 14: self.sxy[r - 12] = value
        elif r == 15: self.sxy = [self.sxy[1], self.sxy[2], value]
        elif 16 <= r <= 19: self.sz[r - 16] = value & 0xffff
        elif r == 23: self.res1 = value
        elif r == 24: self.mac[0] = s32(value)
        elif 25 <= r <= 27: self.mac[r - 24] = s32(value)
        elif r == 30: self.lzcs = s32(value)
        else: raise NotImplementedError(f'COP2 data register {r} write')

    def read_data(self, r):
        if r in (0, 2, 4): return (self.v[r // 2][0] & 0xffff) | (self.v[r // 2][1] & 0xffff) << 16
        if r in (1, 3, 5): return self.v[r // 2][2] & 0xffffffff
        if r == 6: return self.rgbc
        if r == 7: return self.otz
        if 8 <= r <= 11: return self.ir[r - 8] & 0xffffffff
        if 12 <= r <= 14: return self.sxy[r - 12]
        if r == 15: return self.sxy[2]
        if 16 <= r <= 19: return self.sz[r - 16]
        if r == 23: return self.res1
        if 24 <= r <= 27: return self.mac[r - 24] & 0xffffffff
        if r == 30: return self.lzcs & 0xffffffff
        if r == 31:
            value = self.lzcs if self.lzcs >= 0 else ~self.lzcs
            return 32 - value.bit_length()
        raise NotImplementedError(f'COP2 data register {r} read')

    @staticmethod
    def _pairs(array, r, value):
        array[r * 2] = s16(value)
        if r * 2 + 1 < 9: array[r * 2 + 1] = s16(value >> 16)

    def write_control(self, r, value):
        value &= 0xffffffff
        if r <= 4: self._pairs(self.rt, r, value)
        elif r <= 7: self.tr[r - 5] = s32(value)
        elif r <= 12: self._pairs(self.llm, r - 8, value)
        elif r <= 15: self.bk[r - 13] = s32(value)
        elif r <= 20: self._pairs(self.lcm, r - 16, value)
        elif r <= 23: self.fc[r - 21] = s32(value)
        elif r == 24: self.ofx = s32(value)
        elif r == 25: self.ofy = s32(value)
        elif r == 26: self.h = value & 0xffff
        elif r == 27: self.dqa = s16(value)
        elif r == 28: self.dqb = s32(value)
        elif r == 29: self.zsf3 = s16(value)
        elif r == 30: self.zsf4 = s16(value)
        elif r == 31: self.flag = value
        else: raise NotImplementedError(f'COP2 control register {r} write')

    def read_control(self, r):
        def pair(array, r):
            low = array[r * 2] & 0xffff
            return low | ((array[r * 2 + 1] & 0xffff) << 16 if r * 2 + 1 < 9 else (0xffff0000 if array[r * 2] < 0 else 0))
        if r <= 4: return pair(self.rt, r)
        if r <= 7: return self.tr[r - 5] & 0xffffffff
        if r <= 12: return pair(self.llm, r - 8)
        if r <= 15: return self.bk[r - 13] & 0xffffffff
        if r <= 20: return pair(self.lcm, r - 16)
        if r <= 23: return self.fc[r - 21] & 0xffffffff
        if r == 24: return self.ofx & 0xffffffff
        if r == 25: return self.ofy & 0xffffffff
        if r == 26: return s16(self.h) & 0xffffffff
        if r == 27: return self.dqa & 0xffffffff
        if r == 28: return self.dqb & 0xffffffff
        if r == 29: return self.zsf3 & 0xffffffff
        if r == 30: return self.zsf4 & 0xffffffff
        if r == 31: return self.flag
        raise NotImplementedError(f'COP2 control register {r} read')

    # -- commands ---------------------------------------------------------------------------------------------------
    def _mac_ir(self, index, value, shift, lm):
        value = s32(value >> shift)
        self.mac[index] = value
        self.ir[index] = max(0 if lm else -0x8000, min(0x7fff, value))

    def _rtp(self, vector, shift, lm, last):
        sums = []
        for row in range(3):
            total = self.tr[row] << 12
            for column in range(3): total = wrap44(total + self.rt[row * 3 + column] * vector[column])
            sums.append(total)
        for row in range(3): self._mac_ir(row + 1, sums[row], shift, lm)
        z = max(0, min(0xffff, s32(sums[2] >> 12)))
        self.sz = [self.sz[1], self.sz[2], self.sz[3], z]
        if self.h < z * 2:
            shift_z = 0
            while shift_z < 16 and (z << shift_z) & 0x8000 == 0: shift_z += 1
            numerator, divisor = self.h << shift_z, z << shift_z
            u = UNR[(divisor - 0x7fc0) >> 7] + 0x101
            divisor = (0x2000080 - divisor * u) >> 8
            divisor = (0x0000080 + divisor * u) >> 8
            n = min(0x1ffff, (numerator * divisor + 0x8000) >> 16)
        else:
            n = 0x1ffff
        sx = max(-0x400, min(0x3ff, (self.ofx + self.ir[1] * n) >> 16))
        sy = max(-0x400, min(0x3ff, (self.ofy + self.ir[2] * n) >> 16))
        self.sxy = [self.sxy[1], self.sxy[2], (sx & 0xffff) | (sy & 0xffff) << 16]
        if last:
            self.mac[0] = s32(self.dqb + self.dqa * n)
            self.ir[0] = max(0, min(0x1000, self.mac[0] >> 12))

    def command(self, word):
        shift, lm = 12 * (word >> 19 & 1), bool(word >> 10 & 1)
        function = word & 0x3f
        ir = self.ir
        if function == 0x01:      # RTPS
            self._rtp(self.v[0], shift, lm, True)
        elif function == 0x30:    # RTPT
            for k in range(3): self._rtp(self.v[k], shift, lm, k == 2)
        elif function == 0x12:    # MVMVA
            mx, vv, cv = word >> 17 & 3, word >> 15 & 3, word >> 13 & 3
            matrix = (self.rt, self.llm, self.lcm, None)[mx]
            if matrix is None: raise NotImplementedError('MVMVA garbage matrix')
            source = self.v[vv] if vv < 3 else ir[1:]
            base = (self.tr, self.bk, self.fc, [0, 0, 0])[cv]
            if cv == 2: raise NotImplementedError('MVMVA with the far colour (bugged) translation')
            for row in range(3):
                total = base[row] << 12
                for column in range(3): total = wrap44(total + matrix[row * 3 + column] * source[column])
                self._mac_ir(row + 1, total, shift, lm)
        elif function == 0x28:    # SQR
            values = [ir[1] * ir[1], ir[2] * ir[2], ir[3] * ir[3]]
            for index in (1, 2, 3): self._mac_ir(index, values[index - 1], shift, lm)
        elif function == 0x0c:    # OP
            d1, d2, d3 = self.rt[0], self.rt[4], self.rt[8]
            products = (d2 * ir[3] - d3 * ir[2], d3 * ir[1] - d1 * ir[3], d1 * ir[2] - d2 * ir[1])
            for index in (1, 2, 3): self._mac_ir(index, products[index - 1], shift, lm)
        elif function == 0x3d:    # GPF
            products = [ir[index] * ir[0] for index in (1, 2, 3)]
            for index in (1, 2, 3): self._mac_ir(index, products[index - 1], shift, lm)
        else:
            raise NotImplementedError(f'COP2 command {word:#x}')
