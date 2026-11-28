# SPDX-License-Identifier: AGPL-3.0-only
"""Software GPU for a recorded order table (tests/fieldvm/retail_field_frame.py): polygons (flat, shaded, textured; 3 and 4
corners), rectangles and sprites, draw mode (E1) and the drawing offset (E5) and area (E3/E4), 4/8/15-bit textures with
their CLUT, raw and modulated texturing, the four semi-transparency modes and transparent texel 0. Corners are inclusive of
the top-left edge (the GPU's fill rule: x0 <= x < x1). The frame is the drawing area of the environment (its clip)."""
import struct
from PIL import Image


def s11(v): v &= 0x7ff; return v - 0x800 if v & 0x400 else v


def frame_image(vram, clip):
    """The 15-bit frame buffer area <clip> (x, y, w, h) of VRAM as an RGB picture."""
    img = Image.new('RGB', (clip[2], clip[3])); px = img.load()
    for y in range(clip[3]):
        row = ((clip[1] + y) & 511) * 1024
        for x in range(clip[2]):
            w = struct.unpack_from('<H', vram, (row + ((clip[0] + x) & 1023)) * 2)[0]
            px[x, y] = ((w & 31) << 3, (w >> 5 & 31) << 3, (w >> 10 & 31) << 3)
    return img


class Gpu:
    """into_vram: the frame is drawn into the VRAM's frame buffer as the GPU does (15-bit words; semi-transparency reads
    them back; later textures that sample the frame buffer see it), and .img is that buffer's drawing area."""
    def __init__(self, vram, clip, offset, into_vram=False):
        self.vram = vram; self.clip = clip; self.offset = list(offset); self.page = 0; self.area = (clip[0], clip[1], clip[0] + clip[2] - 1, clip[1] + clip[3] - 1)
        self.into_vram = into_vram
        if not into_vram: self.img = Image.new('RGB', (clip[2], clip[3]), (0, 0, 0)); self.px = self.img.load()

    def word(self, x, y): return struct.unpack_from('<H', self.vram, ((y & 511) * 1024 + (x & 1023)) * 2)[0]

    def texel(self, page, clut, u, v):
        tx = (page & 0xf) * 64; ty = (page >> 4 & 1) * 256; depth = page >> 7 & 3; u &= 255; v &= 255
        if depth == 0: idx = self.word(tx + u // 4, ty + v) >> ((u & 3) * 4) & 0xf
        elif depth == 1: idx = self.word(tx + u // 2, ty + v) >> ((u & 1) * 8) & 0xff
        else: return self.word(tx + u, ty + v)
        return self.word((clut & 0x3f) * 16 + idx, clut >> 6)

    def plot(self, x, y, rgb, semi, mode):
        x += self.offset[0]; y += self.offset[1]
        if not (self.area[0] <= x <= self.area[2] and self.area[1] <= y <= self.area[3]): return
        if self.into_vram:
            at = ((y & 511) * 1024 + (x & 1023)) * 2
            if semi:
                w = struct.unpack_from('<H', self.vram, at)[0]; d = ((w & 31) << 3, (w >> 5 & 31) << 3, (w >> 10 & 31) << 3)
                rgb = self.blend(d, rgb, mode)
            struct.pack_into('<H', self.vram, at, (rgb[0] >> 3) | (rgb[1] >> 3) << 5 | (rgb[2] >> 3) << 10 | self.mask)
            return
        X, Y = x - self.clip[0], y - self.clip[1]
        if semi:
            d = self.px[X, Y]
            if mode == 0: rgb = tuple((a + b) // 2 for a, b in zip(d, rgb))
            elif mode == 1: rgb = tuple(min(255, a + b) for a, b in zip(d, rgb))
            elif mode == 2: rgb = tuple(max(0, a - b) for a, b in zip(d, rgb))
            else: rgb = tuple(min(255, a + b // 4) for a, b in zip(d, rgb))
        self.px[X, Y] = rgb

    @staticmethod
    def blend(d, rgb, mode):
        if mode == 0: return tuple((a + b) // 2 for a, b in zip(d, rgb))
        if mode == 1: return tuple(min(255, a + b) for a, b in zip(d, rgb))
        if mode == 2: return tuple(max(0, a - b) for a, b in zip(d, rgb))
        return tuple(min(255, a + b // 4) for a, b in zip(d, rgb))

    def shade(self, colour, texture, raw, semi_cmd, page):
        """A pixel's colour and whether it is drawn semi-transparently; None = transparent texel."""
        mode = page >> 5 & 3
        self.mask = 0
        if texture is None: return colour, semi_cmd, mode
        if texture == 0: return None
        self.mask = texture & 0x8000
        rgb = ((texture & 31) << 3, (texture >> 5 & 31) << 3, (texture >> 10 & 31) << 3)
        if not raw: rgb = tuple(min(255, c * m // 128) for c, m in zip(rgb, colour))
        return rgb, semi_cmd and bool(texture & 0x8000), mode

    def triangle(self, v, semi, raw, page, clut, textured, gouraud):
        (x0, y0), (x1, y1), (x2, y2) = [p[0] for p in v]
        area = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
        if area == 0: return
        for y in range(max(min(y0, y1, y2), -2048), max(y0, y1, y2)):
            for x in range(min(x0, x1, x2), max(x0, x1, x2)):
                px, py = x + .5, y + .5
                w0 = ((x1 - px) * (y2 - py) - (x2 - px) * (y1 - py)) / area
                w1 = ((x2 - px) * (y0 - py) - (x0 - px) * (y2 - py)) / area
                w2 = 1 - w0 - w1
                if w0 < 0 or w1 < 0 or w2 < 0: continue
                c = v[0][1] if not gouraud else tuple(int(w0 * v[0][1][i] + w1 * v[1][1][i] + w2 * v[2][1][i]) for i in range(3))
                t = None
                if textured:
                    u = int(w0 * v[0][2][0] + w1 * v[1][2][0] + w2 * v[2][2][0]); vv = int(w0 * v[0][2][1] + w1 * v[1][2][1] + w2 * v[2][2][1])
                    t = self.texel(page, clut, u, vv)
                s = self.shade(c, t, raw, semi, page)
                if s: self.plot(x, y, s[0], s[1], s[2])

    def run(self, prims):
        for p in prims:
            words = struct.unpack('<%dI' % (len(p) // 4), p); at = 0
            while at < len(words):
                w = words[at]; code = w >> 24
                if code == 0xe1: self.page = w & 0x7ff; at += 1; continue
                if code == 0xe3: self.area = (w & 0x3ff, w >> 10 & 0x3ff, self.area[2], self.area[3]); at += 1; continue
                if code == 0xe4: self.area = (self.area[0], self.area[1], w & 0x3ff, w >> 10 & 0x3ff); at += 1; continue
                if code == 0xe5: self.offset = [s11(w), s11(w >> 11)]; at += 1; continue
                if 0x20 <= code < 0x40:
                    gouraud, quad, textured = bool(code & 0x10), bool(code & 8), bool(code & 4)
                    semi, raw = bool(code & 2), bool(code & 1)
                    n = 4 if quad else 3; verts = []; i = at; colour = None; page = self.page; clut = 0
                    for k in range(n):
                        if k == 0 or gouraud: c = words[i]; colour = (c & 255, c >> 8 & 255, c >> 16 & 255); i += 1
                        xy = words[i]; i += 1; uv = None
                        if textured:
                            t = words[i]; i += 1; uv = (t & 255, t >> 8 & 255)
                            if k == 0: clut = t >> 16
                            if k == 1: page = (t >> 16) & 0x1ff
                        verts.append(((s11(xy), s11(xy >> 16)), colour, uv))
                    at = i
                    self.triangle(verts[0:3], semi, raw, page, clut, textured, gouraud)
                    if quad: self.triangle(verts[1:4], semi, raw, page, clut, textured, gouraud)
                    continue
                if 0x60 <= code < 0x80:
                    textured, semi, raw = bool(code & 4), bool(code & 2), bool(code & 1); size = code >> 3 & 3
                    c = w; colour = (c & 255, c >> 8 & 255, c >> 16 & 255); xy = words[at + 1]; i = at + 2; u = v = clut = 0
                    if textured: t = words[i]; i += 1; u, v, clut = t & 255, t >> 8 & 255, t >> 16
                    if size == 0: wh = words[i]; i += 1; width, height = wh & 0xffff, wh >> 16
                    else: width = height = (1, 8, 16)[size - 1]
                    at = i; x0, y0 = s11(xy), s11(xy >> 16)
                    for y in range(height):
                        for x in range(width):
                            t = self.texel(self.page, clut, u + x, v + y) if textured else None
                            s = self.shade(colour, t, raw, semi, self.page)
                            if s: self.plot(x0 + x, y0 + y, s[0], s[1], s[2])
                    continue
                if 0x40 <= code < 0x60:   # lines: not drawn by the field's title frame; skipped
                    at = len(words); continue
                if 0x80 <= code < 0xa0 and at + 3 < len(words):
                    # VRAM-to-VRAM copy (SetDrawMove, 80043e4c: 0x80, source x|y<<16, destination x|y<<16, width|height<<16):
                    # whole 16-bit words, mask bits kept, neither the drawing area nor the offset applies. The GPU copies line
                    # by line from the top, so an overlapping copy upwards reads lines before they are overwritten.
                    src, dst, wh = words[at + 1], words[at + 2], words[at + 3]; at += 4
                    sx, sy, dx, dy = src & 0x3ff, src >> 16 & 0x1ff, dst & 0x3ff, dst >> 16 & 0x1ff
                    width, height = ((wh & 0xffff) - 1 & 0x3ff) + 1, ((wh >> 16) - 1 & 0x1ff) + 1
                    if self.into_vram:
                        for y in range(height):
                            row = [self.word(sx + x, sy + y) for x in range(width)]
                            for x in range(width): struct.pack_into('<H', self.vram, (((dy + y) & 511) * 1024 + ((dx + x) & 1023)) * 2, row[x])
                    continue
                if code == 0x02 and at + 2 < len(words):   # fill rectangle (no offset, no area): x|y<<16, width|height<<16
                    xy, wh = words[at + 1], words[at + 2]; at += 3
                    if self.into_vram:
                        c = w & 0xffffff; word = struct.pack('<H', (c & 255) >> 3 | (c >> 8 & 255) >> 3 << 5 | (c >> 16 & 255) >> 3 << 10)
                        x0, y0 = xy & 0x3f0, xy >> 16 & 0x1ff; width, height = ((wh & 0x3ff) + 15) & ~15, wh >> 16 & 0x1ff
                        for y in range(height):
                            for x in range(width):
                                at2 = ((y0 + y) & 511) * 2048 + ((x0 + x) & 1023) * 2; self.vram[at2:at2 + 2] = word
                    continue
                at += 1
        if self.into_vram: self.img = frame_image(self.vram, self.clip)
        return self.img
