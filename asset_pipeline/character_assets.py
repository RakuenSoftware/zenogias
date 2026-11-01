"""Convert disc sprite pieces to ordinary images and native animation timelines."""
from pathlib import Path
import struct
import numpy as np
from PIL import Image


class CharacterAssetImporter:
    def __init__(self, data):
        self.data = data
        self.count = struct.unpack_from('<I', data)[0]
        if self.count < 3:
            raise ValueError('Invalid sprite bundle.')
        self.anim, self.frames, self.palette = struct.unpack_from('<3I', data, 4)
        self.frame_count = struct.unpack_from('<H', data, self.frames)[0] & 0x1ff
        if struct.unpack_from('<H', data, self.frames)[0] & 0x8000:
            raise ValueError('Prebacked NPC sprite format is not yet enabled.')
        self.images = {}

    def frame(self, number):
        if number in self.images:
            return self.images[number]
        if not 1 <= number <= self.frame_count:
            raise ValueError('Sprite frame index out of bounds.')
        base = self.frames + struct.unpack_from('<H', self.data, self.frames + number * 2)[0]
        header = self.data[base]
        count = header & 63
        cursor = base + 6 + count * 4
        pieces = []
        flip_y = False
        for i in range(count):
            while self.data[cursor] & 0x80:
                control = self.data[cursor]
                cursor += 1
                if control & 0x40:
                    raise ValueError('Subgroup sprite transformations require explicit conversion.')
                flip_y = bool(control & 4)
                if control & 1:cursor += 1
                if control & 2:cursor += 1
            flags = self.data[cursor]
            tile = self.frames + struct.unpack_from('<H', self.data, base + 6 + i * 4)[0] * 4
            width, height, depth = struct.unpack_from('<BBH', self.data, tile)
            depth &= 1
            raw = np.frombuffer(self.data, dtype=np.uint8, count=width * height // (2 if depth == 0 else 1), offset=tile + 4)
            if depth == 0:
                indices = np.empty(raw.size * 2, dtype=np.uint8)
                indices[::2] = raw & 15
                indices[1::2] = raw >> 4
            else:indices = raw
            indices = indices.reshape(height, width)
            colors = np.frombuffer(self.data, dtype='<u2', count=(256 if depth else 16), offset=self.palette + 4 + (flags & 15) * 32)
            values = colors[indices]
            rgba = np.empty((height, width, 4), dtype=np.uint8)
            for channel, shift in enumerate((0, 5, 10)):rgba[:, :, channel] = ((values >> shift) & 31) * 255 // 31
            rgba[:, :, 3] = np.where(values == 0, 0, 255)
            image = Image.fromarray(rgba)
            if flags & 64:image = image.transpose(Image.Transpose.FLIP_LEFT_RIGHT)
            if flip_y:image = image.transpose(Image.Transpose.FLIP_TOP_BOTTOM)
            if header & 0x80:
                x, y = struct.unpack_from('<2h', self.data, cursor + 1)
                cursor += 5
            else:
                x, y = struct.unpack_from('<2b', self.data, cursor + 1)
                cursor += 3
            pieces.append((x, y, image))
        left, top = min(p[0] for p in pieces), min(p[1] for p in pieces)
        right = max(x + im.width for x, y, im in pieces)
        bottom = max(y + im.height for x, y, im in pieces)
        result = Image.new('RGBA', (right - left, bottom - top))
        for x, y, image in pieces:result.alpha_composite(image, (x - left, y - top))
        metadata = dict(file=f'frame-{number:03d}.png', size=list(result.size), offset=[left + result.width / 2, -top - result.height / 2])
        self.images[number] = result, metadata
        return result, metadata

    def locomotion(self, destination):
        destination = Path(destination)
        destination.mkdir(parents=True, exist_ok=True)
        animations = {}
        for animation_id, name in [(0, 'idle'), (1, 'walk')]:
            start = self.anim + struct.unpack_from('<H', self.data, self.anim + 2 + animation_id * 2)[0]
            mode = struct.unpack_from('<H', self.data, start)[0] & 3
            if mode != 2:
                raise ValueError('Expected five-direction locomotion animation.')
            for direction in range(5):
                table = start + 4 + direction * 2 + struct.unpack_from('<H', self.data, start + 4 + direction * 2)[0]
                cursor = start + 2 + struct.unpack_from('<H', self.data, start + 2)[0]
                sequence, frame, table_index = [], 0, -1
                for instruction in range(256):
                    op = self.data[cursor]
                    cursor += 1
                    if op in (0x81, 0x82):break
                    if op == 0x84:continue  # Reserved, no effect in the released field VM.
                    if op == 0xa0:
                        cursor += 1  # Movement speed is independent of frame timing.
                        continue
                    if op >= 0x40:
                        raise ValueError(f'Unsupported locomotion animation instruction {op:#x}')
                    if op < 0x10:frame += 1
                    elif op < 0x20:
                        table_index += 1
                        entry = struct.unpack_from('<H', self.data, table + table_index * 2)[0]
                        frame = entry & 0x1ff
                        if entry & 0x200:raise ValueError('Per-frame sprite mirroring needs explicit conversion.')
                    elif op < 0x30:
                        raise ValueError('Reverse frame-table animation needs explicit conversion.')
                    if not frame:raise ValueError('Animation holds before selecting a frame.')
                    sequence.append(dict(frame=frame, ticks=(op & 15) + 1))
                    self.frame(frame)
                else:raise ValueError('Unterminated locomotion animation.')
                if not sequence:raise ValueError('Empty locomotion animation.')
                animations[f'{name}.{direction}'] = sequence
        frames = {}
        for number, (image, metadata) in self.images.items():
            image.save(destination / metadata['file'])
            frames[str(number)] = metadata
        return dict(schema=1, frames=frames, animations=animations, pixel_size=1 / 32)
