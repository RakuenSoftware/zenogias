# SPDX-License-Identifier: AGPL-3.0-only
"""Draw one frame of the retail window oracle (tests/fieldvm/retail_window_draw.py output) over a backdrop, as the GPU would:
the frame's packets in order with the VRAM words the oracle recorded for each textured packet (a dump frame), draw modes
(E1h page and blend rate, E2h texture window), SPRT / POLY_FT4 (axis-aligned) texels modulated by colour / 128 unless raw,
word 0 transparent, semi-transparent texels (STP) and tiles blended at the rate (0 half, 1 add, 2 subtract, 3 quarter add).
The backdrop is a capture of the field without its windows (FootageDriver --bare); the 320 x 224 frame is placed as the
field scene's dialogue layer places it (FieldScene.ResizeDialogueLayer: the largest 4:3 box, centred, 224 lines to its
height), each virtual pixel covering the screen pixels whose centres fall in it.

usage: window_oracle_png.py cases.json CASE FRAME backdrop.png out.png
"""
import json, sys
from PIL import Image


def rgb(word):
    return tuple((word >> shift & 31) * 255 // 31 for shift in (0, 5, 10))


def main():
    cases, name, frame, backdrop, out = sys.argv[1], sys.argv[2], int(sys.argv[3]), sys.argv[4], sys.argv[5]
    case = next(c for c in json.load(open(cases))['cases'] if c['name'] == name)
    record = next(f for f in case['frames'] if f['frame'] == frame)
    if 'texels' not in record: raise SystemExit(f'frame {frame} of {name} is not a dump frame')
    image = Image.open(backdrop).convert('RGB'); pixels = image.load(); mode = 0
    fit_w = min(image.width, image.height * 4 / 3); fit_h = min(image.height, image.width * 3 / 4)
    left, top = (image.width - fit_w) / 2, (image.height - fit_h) / 2; sx, sy = fit_w / 320, fit_h / 224
    columns = [[X for X in range(image.width) if int((X + 0.5 - left) // sx) == x] for x in range(320)]
    rows = [[Y for Y in range(image.height) if int((Y + 0.5 - top) // sy) == y] for y in range(224)]

    def put(x, y, colour, semi):
        if not (0 <= x < 320 and 0 <= y < 224): return
        rate = mode >> 5 & 3
        for Y in rows[y]:
            for X in columns[x]:
                b = pixels[X, Y]
                if not semi: c = colour
                elif rate == 0: c = tuple((p + q) // 2 for p, q in zip(b, colour))
                elif rate == 1: c = tuple(min(255, p + q) for p, q in zip(b, colour))
                elif rate == 2: c = tuple(max(0, p - q) for p, q in zip(b, colour))
                else: c = tuple(min(255, p + q // 4) for p, q in zip(b, colour))
                pixels[X, Y] = c

    def texel(word, tint, raw, semi_packet, x, y):
        if word == 0: return
        colour = rgb(word)
        if not raw: colour = tuple(min(255, c * t // 128) for c, t in zip(colour, tint))
        put(x, y, colour, semi_packet and bool(word & 0x8000))

    for words, texels in zip(record['packets'], record['texels']):
        code = words[0] >> 24; tint = (words[0] & 0xff, words[0] >> 8 & 0xff, words[0] >> 16 & 0xff)
        def point(w): return ((w & 0xffff) ^ 0x8000) - 0x8000, ((w >> 16) ^ 0x8000) - 0x8000
        if code == 0xe1: mode = words[0] & 0x7ff
        elif 0x60 <= code <= 0x63:
            (x, y), w, h = point(words[1]), words[2] & 0xffff, words[2] >> 16
            for j in range(h):
                for i in range(w): put(x + i, y + j, tint, bool(code & 2))
        elif 0x64 <= code <= 0x67:
            (x, y), w, h = point(words[1]), words[3] & 0xffff, words[3] >> 16
            for j in range(h):
                for i in range(w): texel(texels[j * w + i], tint, bool(code & 1), bool(code & 2), x + i, y + j)
        elif 0x2c <= code <= 0x2f:
            (x0, y0), (x1, _), (_, y2) = point(words[1]), point(words[3]), point(words[5])
            us = [words[k] & 0xff for k in (2, 4, 6, 8)]; vs = [words[k] >> 8 & 0xff for k in (2, 4, 6, 8)]
            umin, vmin, span = min(us), min(vs), max(us) - min(us) + 1
            for y in range(min(y0, y2), max(y0, y2)):
                v = vs[0] + (y - y0) * (vs[2] - vs[0]) // (y2 - y0)
                for x in range(min(x0, x1), max(x0, x1)):
                    u = us[0] + (x - x0) * (us[1] - us[0]) // (x1 - x0)
                    texel(texels[(v - vmin) * span + (u - umin)], tint, bool(code & 1), bool(code & 2), x, y)
    image.save(out)


if __name__ == '__main__':
    main()
