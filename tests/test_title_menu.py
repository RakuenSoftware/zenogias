"""Synthetic menu bundle: validate palette lookup without any retail asset data."""
import struct
import unittest
from asset_pipeline.title_menu import extract_title_menu


def literal(data):
    return struct.pack('<I', len(data)) + b''.join(b'\0' + data[i:i + 8] for i in range(0, len(data), 8))


def tim(x, y, words):
    return struct.pack('<III4H', 16, 2, 12 + 2 * len(words), x, y, len(words), 1) + struct.pack(f'<{len(words)}H', *words)


class MenuFixture:
    dirs = [0] * 16 + [2]

    def __init__(self, invalid_bounds=False):
        palette = tim(0, 511, [0, 0x7fff] + [0] * 14)
        image = tim(1024 if invalid_bounds else 448, 0, [1])
        images = struct.pack('<I33I', 33, *([136] * 33)) + image
        descriptor = struct.pack('<HH6h7H2B', 1, 0, 0, 0, 1, 1, 0, 0, 4, 0, 0, 0, 511, 448, 0, 0, 0)
        header_size = 4 + 385 * 2
        font = struct.pack('<I', 385) + struct.pack('<385H', *([header_size] * 385)) + descriptor
        parts = [literal(part) for part in [palette, images, font]]
        offsets = [36, 36 + len(parts[0]), 36 + len(parts[0]) + len(parts[1])]
        self.data = struct.pack('<I8I', 8, *offsets, 0, 0, 0, 0, 0) + b''.join(parts)

    def file(self, index):
        assert index == 1
        return self.data


class TitleMenuTests(unittest.TestCase):
    def test_original_palette_and_added_word(self):
        assets, source = extract_title_menu(MenuFixture())
        self.assertEqual(source['fat_index'], 1)
        self.assertEqual(assets['new_game'][0].getpixel((0, 0)), (255, 255, 255, 255))
        self.assertEqual(assets['cursor'][1]['glyph'], 0x108)
        self.assertIn('authored', assets['settings'][1])
        self.assertEqual(assets['settings'][0].width, 16)

    def test_rejects_tim_upload_past_bounds(self):
        with self.assertRaisesRegex(ValueError, 'bounds'):
            extract_title_menu(MenuFixture(invalid_bounds=True))
