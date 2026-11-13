"""A PlayStation GTE (COP2) model for whole-frame retail oracles: the data and control registers and the commands the
field's draw uses (RTPS, RTPT, NCLIP, MVMVA, AVSZ3, AVSZ4, SQR, OP, GPF, GPL, and with lighting=True the lighting and
depth-cue commands NCS/NCT/NCDS/NCDT/NCCS/NCCT/CC/CDP/DPCS/DPCT/INTPL/DCPL; without it they pass the colour register RGBC
through, which the geometry never reads). Registers and
saturation follow the documented hardware (psx-spx 'Geometry Transformation Engine'); the perspective division is the
GTE's UNR table division, as tests/fieldvm/psx_gte_model.py and tests/validate_menu_draw_retail.py use."""


def s16(v): v &= 0xffff; return v - 0x10000 if v & 0x8000 else v
def s32(v): v &= 0xffffffff; return v - 0x100000000 if v & 0x80000000 else v


UNR = [max(0, (0x40000 // (i + 0x100) + 1) // 2 - 0x101) for i in range(0x101)]


def divide(h, sz3):
    """The GTE's division H / SZ3 (1.16), with its overflow result 0x1ffff."""
    if h >= sz3 * 2: return 0x1ffff
    z = 0
    while z < 16 and (sz3 << z) & 0x8000 == 0: z += 1
    n = h << z; d = sz3 << z
    u = UNR[(d - 0x7fc0) >> 7] + 0x101
    d = (0x2000080 - d * u) >> 8
    d = (0x0000080 + d * u) >> 8
    return min(0x1ffff, (n * d + 0x8000) >> 16)


class Gte:
    def __init__(self, lighting=False):
        self.d = [0] * 32; self.c = [0] * 32; self.lighting = lighting

    # Register access ------------------------------------------------------------------------------------------------
    def read_data(self, r):
        d = self.d
        if r in (1, 3, 5, 8, 9, 10, 11): return s16(d[r]) & 0xffffffff
        if r in (7, 16, 17, 18, 19): return d[r] & 0xffff
        if r == 15: return d[14]
        if r == 28 or r == 29:
            return (min(31, max(0, s16(d[9]) >> 7)) | min(31, max(0, s16(d[10]) >> 7)) << 5 | min(31, max(0, s16(d[11]) >> 7)) << 10)
        if r == 31:
            v = d[30] & 0xffffffff; v = v if not v & 0x80000000 else ~v & 0xffffffff
            return 32 - v.bit_length()
        return d[r] & 0xffffffff

    def write_data(self, r, v):
        v &= 0xffffffff
        if r == 15: self.d[12], self.d[13], self.d[14] = self.d[13], self.d[14], v; self.d[15] = v; return
        if r == 28:
            self.d[9] = (v & 31) << 7; self.d[10] = (v >> 5 & 31) << 7; self.d[11] = (v >> 10 & 31) << 7; return
        if r in (29, 31): return
        self.d[r] = v

    def read_control(self, r):
        c = self.c[r]
        if r in (4, 12, 20, 26, 27, 29, 30): return s16(c) & 0xffffffff
        return c & 0xffffffff

    def write_control(self, r, v):
        self.c[r] = v & 0xffffffff

    # Helpers ---------------------------------------------------------------------------------------------------------
    def matrix(self, base):
        c = self.c; w = [c[base], c[base + 1], c[base + 2], c[base + 3], c[base + 4]]
        e = [s16(w[0]), s16(w[0] >> 16), s16(w[1]), s16(w[1] >> 16), s16(w[2]), s16(w[2] >> 16), s16(w[3]), s16(w[3] >> 16), s16(w[4])]
        return [e[0:3], e[3:6], e[6:9]]

    def vector(self, n):
        d = self.d
        return [s16(d[n * 2]), s16(d[n * 2] >> 16), s16(d[n * 2 + 1])]

    def set_mac_ir(self, macs, shift, lm):
        lo = 0 if lm else -0x8000
        for i, m in enumerate(macs):
            m >>= shift
            self.d[25 + i] = m & 0xffffffff
            self.d[9 + i] = max(lo, min(0x7fff, m)) & 0xffffffff

    def push_z(self, z):
        self.d[16], self.d[17], self.d[18] = self.d[17], self.d[18], self.d[19]
        self.d[19] = max(0, min(0xffff, z))

    def push_xy(self, x, y):
        self.d[12], self.d[13] = self.d[13], self.d[14]
        self.d[14] = (max(-0x400, min(0x3ff, x)) & 0xffff) | (max(-0x400, min(0x3ff, y)) & 0xffff) << 16

    def rtp(self, n, sf, last):
        r = self.matrix(0); t = [s32(self.c[5]), s32(self.c[6]), s32(self.c[7])]; v = self.vector(n)
        macs = [t[i] * 0x1000 + r[i][0] * v[0] + r[i][1] * v[1] + r[i][2] * v[2] for i in range(3)]
        shift = 12 if sf else 0
        self.set_mac_ir(macs, shift, False)
        self.push_z(macs[2] >> 12)
        h = self.c[26] & 0xffff
        q = divide(h, self.d[19])
        ofx, ofy = s32(self.c[24]), s32(self.c[25])
        ir1, ir2 = s16(self.d[9]), s16(self.d[10])
        self.push_xy((ir1 * q + ofx) >> 16, (ir2 * q + ofy) >> 16)
        if last:
            dqa, dqb = s16(self.c[27]), s32(self.c[28])
            mac0 = dqb + dqa * q; self.d[24] = mac0 & 0xffffffff
            self.d[8] = max(0, min(0x1000, mac0 >> 12))

    # Commands --------------------------------------------------------------------------------------------------------
    def command(self, word):
        f = word & 0x3f; sf = word >> 19 & 1; lm = word >> 10 & 1; d = self.d
        if f == 0x01: self.rtp(0, sf, True)
        elif f == 0x30:
            for n in range(3): self.rtp(n, sf, n == 2)
        elif f == 0x06:
            (x0, y0), (x1, y1), (x2, y2) = [(s16(d[r]), s16(d[r] >> 16)) for r in (12, 13, 14)]
            d[24] = (x0 * y1 + x1 * y2 + x2 * y0 - x0 * y2 - x1 * y0 - x2 * y1) & 0xffffffff
        elif f == 0x12:
            mx, vx, tx = word >> 17 & 3, word >> 15 & 3, word >> 13 & 3
            m = self.matrix([0, 8, 16, 0][mx])
            v = self.vector(vx) if vx < 3 else [s16(d[9]), s16(d[10]), s16(d[11])]
            t = [[s32(self.c[5]), s32(self.c[6]), s32(self.c[7])], [s32(self.c[13]), s32(self.c[14]), s32(self.c[15])],
                 [s32(self.c[21]), s32(self.c[22]), s32(self.c[23])], [0, 0, 0]][tx]
            self.set_mac_ir([t[i] * 0x1000 + m[i][0] * v[0] + m[i][1] * v[1] + m[i][2] * v[2] for i in range(3)], 12 if sf else 0, lm)
        elif f in (0x2d, 0x2e):
            zs = [d[r] & 0xffff for r in ((17, 18, 19) if f == 0x2d else (16, 17, 18, 19))]
            k = s16(self.c[29] if f == 0x2d else self.c[30]); mac0 = k * sum(zs)
            d[24] = mac0 & 0xffffffff; d[7] = max(0, min(0xffff, mac0 >> 12))
        elif f == 0x28:
            self.set_mac_ir([s16(d[9 + i]) * s16(d[9 + i]) for i in range(3)], 12 if sf else 0, lm)
        elif f == 0x0c:
            r = self.matrix(0); dg = [r[0][0], r[1][1], r[2][2]]; ir = [s16(d[9]), s16(d[10]), s16(d[11])]
            self.set_mac_ir([ir[2] * dg[1] - ir[1] * dg[2], ir[0] * dg[2] - ir[2] * dg[0], ir[1] * dg[0] - ir[0] * dg[1]], 12 if sf else 0, lm)
        elif f in (0x3d, 0x3e):
            ir0 = s16(d[8]); ir = [s16(d[9]), s16(d[10]), s16(d[11])]
            base = [s32(d[25]) << (12 if sf else 0), s32(d[26]) << (12 if sf else 0), s32(d[27]) << (12 if sf else 0)] if f == 0x3e else [0, 0, 0]
            self.set_mac_ir([base[i] + ir0 * ir[i] for i in range(3)], 12 if sf else 0, lm)
            self.push_rgb()
        elif not self.lighting:
            # Lighting and depth cueing: the colour register passes through (the oracle compares geometry, not shading).
            self.push_rgb(); self.push_rgb(); self.push_rgb()
        elif f in (0x13, 0x16, 0x1e, 0x20, 0x1b, 0x3f):   # NCDS, NCDT, NCS, NCT, NCCS, NCCT: normal, light, colour
            shift = 12 if sf else 0
            for n in (range(3) if f in (0x16, 0x20, 0x3f) else range(1)):
                self.light(self.vector(n), shift, lm)
                self.colour_matrix(shift, lm)
                macs = self.times_rgb()
                if f in (0x13, 0x16): self.depth_cue(macs, shift, lm)
                elif f in (0x1b, 0x3f): self.finish(macs, shift, lm)
                else: self.finish_plain(shift, lm)
        elif f in (0x1c, 0x14):                       # CC, CDP: colour of IR
            shift = 12 if sf else 0
            self.colour_matrix(shift, lm); macs = self.times_rgb()
            if f == 0x14: self.depth_cue(macs, shift, lm)
            else: self.finish(macs, shift, lm)
        elif f in (0x10, 0x2a):                       # DPCS, DPCT: the colour (or the FIFO) cued toward the far colour
            shift = 12 if sf else 0
            for n in (range(3) if f == 0x2a else range(1)):
                rgb = self.d[20] if f == 0x2a else self.d[6]
                code = rgb >> 24
                self.depth_cue([(rgb >> (8 * i) & 0xff) << 16 for i in range(3)], shift, lm, code)
        elif f == 0x11:                               # INTPL: IR cued toward the far colour
            shift = 12 if sf else 0
            self.depth_cue([s16(d[9 + i]) << 12 for i in range(3)], shift, lm)
        elif f == 0x29:                               # DCPL
            shift = 12 if sf else 0
            self.depth_cue(self.times_rgb(), shift, lm)
        else:
            raise NotImplementedError('GTE command %08x' % word)

    # Lighting (psx-spx 'GTE Lighting'): LLM c[8..12], BK c[13..15], LCM c[16..20], FC c[21..23], RGBC d[6], IR0 d[8].
    def light(self, v, shift, lm):
        m = self.matrix(8); self.set_mac_ir([m[i][0] * v[0] + m[i][1] * v[1] + m[i][2] * v[2] for i in range(3)], shift, lm)

    def colour_matrix(self, shift, lm):
        m = self.matrix(16); bk = [s32(self.c[13]), s32(self.c[14]), s32(self.c[15])]; ir = [s16(self.d[9 + i]) for i in range(3)]
        self.set_mac_ir([bk[i] * 0x1000 + m[i][0] * ir[0] + m[i][1] * ir[1] + m[i][2] * ir[2] for i in range(3)], shift, lm)

    def times_rgb(self):
        rgb = self.d[6]
        return [((rgb >> (8 * i) & 0xff) * s16(self.d[9 + i])) << 4 for i in range(3)]

    def depth_cue(self, macs, shift, lm, code=None):
        fc = [s32(self.c[21 + i]) for i in range(3)]; ir0 = s16(self.d[8])
        ir = [max(-0x8000, min(0x7fff, ((fc[i] << 12) - macs[i]) >> shift)) for i in range(3)]
        self.finish([ir[i] * ir0 + macs[i] for i in range(3)], shift, lm, code)

    def finish(self, macs, shift, lm, code=None):
        self.set_mac_ir(macs, shift, lm); self.push_colour(code)

    def finish_plain(self, shift, lm):
        # NCS / NCT: the colour matrix result itself (psx-spx: Color FIFO = [MAC1/16, MAC2/16, MAC3/16, CODE]); unlike
        # NCCS / NCCT / NCDS / CC they do not multiply by RGBC, whose colour bytes the draw-time records (8002f2e0 and
        # its column-1 neighbours) never load.
        self.push_colour()

    def push_colour(self, code=None):
        d = self.d
        if code is None: code = d[6] >> 24
        r, g, b = [max(0, min(0xff, s32(d[25 + i]) >> 4)) for i in range(3)]
        d[20], d[21], d[22] = d[21], d[22], r | g << 8 | b << 16 | code << 24

    def push_rgb(self):
        self.d[20], self.d[21], self.d[22] = self.d[21], self.d[22], self.d[6]
