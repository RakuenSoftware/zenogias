"""Convert the US menu TIMs and glyph descriptors to ordinary RGBA images.

This is an offline asset conversion; no PS1 drawing implementation runs in-game.
The added Settings word uses the disc's alphabet rather than a replacement font.
"""
import struct
from PIL import Image
from .xenogears_disc import unpack


def extract_title_menu(disc):
    index = disc.dirs[16] - 1
    data = disc.file(index)
    if struct.unpack_from('<I', data)[0] != 8:
        raise ValueError('Unrecognized US menu resource bundle.')
    parts = [unpack(data[struct.unpack_from('<I', data, 4 + i * 4)[0]:]) for i in range(3)]
    vram = [0] * (1024 * 512)

    def upload_tim(blob):
        magic, flags = struct.unpack_from('<II', blob)
        if magic != 16:
            raise ValueError('Invalid menu TIM.')
        offset = 8
        for _ in range(2 if flags & 8 else 1):
            size, x, y, width, height = struct.unpack_from('<I4H', blob, offset)
            if x + width > 1024 or y + height > 512 or size != 12 + width * height * 2:
                raise ValueError('Invalid menu TIM upload bounds.')
            for row in range(height):
                start = (y + row) * 1024 + x
                vram[start:start + width] = struct.unpack_from(
                    f'<{width}H', blob, offset + 12 + row * width * 2)
            offset += size

    images = parts[1]
    count = struct.unpack_from('<I', images)[0]
    if count != 33:
        raise ValueError('Unrecognized US menu image bundle.')
    for i in range(count):
        upload_tim(images[struct.unpack_from('<I', images, 4 + i * 4)[0]:])
    upload_tim(parts[0])
    font = parts[2]
    if struct.unpack_from('<I', font)[0] != 385:
        raise ValueError('Unrecognized US menu font.')

    def glyph(number):
        offset = struct.unpack_from('<H', font, 4 + number * 2)[0]
        if struct.unpack_from('<H', font, offset)[0] != 1:
            raise ValueError('Expected a single menu glyph polygon.')
        u, v, width, height, dx, dy, _, _, depth, cx, cy, tx, ty, fx, fy = struct.unpack_from(
            '<6h7H2B', font, offset + 4)
        if depth not in (0, 1):
            raise ValueError('Unsupported menu glyph depth.')
        result = Image.new('RGBA', (width, height))
        pixels = []
        packing = 4 if depth == 0 else 2
        for y in range(height):
            for x in range(width):
                position = u + x
                word = vram[((ty & ~255) + v + y) * 1024 + (tx & ~63) + position // packing]
                palette_index = (word >> ((position % packing) * (16 // packing))) & ((1 << (16 // packing)) - 1)
                color = vram[cy * 1024 + cx + palette_index]
                pixels.append(tuple(((color >> shift) & 31) * 255 // 31 for shift in (0, 5, 10)) + (255 if color else 0,))
        result.putdata(pixels)
        if fx:
            result = result.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
        if fy:
            result = result.transpose(Image.Transpose.FLIP_TOP_BOTTOM)
        return result, [dx, dy]

    assets = {}
    for name, number in [('new_game', 0x123), ('continue', 0x124), ('sound', 0x125),
                         ('cursor', 0x108), ('orb', 0x109), ('orb_selected', 0x116)]:
        image, offset = glyph(number)
        assets[name] = (image, dict(glyph=number, offset=offset))
    # The US menu alphabet is 0-9, A-Z, a-z. Keep its original pixel shapes.
    letters = [glyph(10 + ord(c) - ord('A') if c.isupper() else 36 + ord(c) - ord('a'))[0]
               for c in 'Settings']
    letters = [im.crop((im.getbbox()[0], 0, im.getbbox()[2] + 1, im.height)) for im in letters]
    label = Image.new('RGBA', (sum(im.width for im in letters), max(im.height for im in letters)))
    x = 0
    for im in letters:
        label.alpha_composite(im, (x, 0))
        x += im.width
    assets['settings'] = (label, dict(authored='Settings composed from original menu alphabet'))
    return assets, dict(fat_index=index, directory=16, font_component=2, image_component=1)
