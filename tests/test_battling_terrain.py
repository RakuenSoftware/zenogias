"""Independent synthetic Battling terrain; no original game assets in fixtures."""
import struct
import unittest

from asset_pipeline.battling_terrain import decode_terrain


class BattlingTerrainTests(unittest.TestCase):
    def test_cells_split_into_height_tile_and_class(self):
        words = [0] * (128 * 128)
        # Cell (x=3, z=2): height -103, orientation 2, page 1, tile (5, 9), class 3.
        words[2 * 128 + 3] = (-103 & 0xffff) | 2 << 16 | 1 << 18 | 5 << 20 | 3 << 24 | 9 << 28
        words[1] = 15
        terrain = decode_terrain(struct.pack('<16384I', *words) + b'\0')
        cell = 2 * 128 + 3
        self.assertEqual((terrain['cells'], terrain['cell_size']), (128, 0x100))
        self.assertEqual(terrain['heights'][cell], -1236)
        self.assertEqual(terrain['heights'][1], 180)
        self.assertEqual((terrain['orientations'][cell], terrain['pages'][cell], terrain['tiles'][cell], terrain['classes'][cell]), (2, 1, (5, 9), 3))
        self.assertEqual((terrain['heights'][0], terrain['classes'][0], terrain['tiles'][0]), (0, 0, (0, 0)))

    def test_truncated_or_unread_bits_are_rejected(self):
        with self.assertRaisesRegex(ValueError, 'Truncated Battling terrain'):
            decode_terrain(bytes(128 * 128 * 4 - 1))
        with self.assertRaisesRegex(ValueError, 'unread bit'):
            decode_terrain(struct.pack('<I', 1 << 26) + bytes(128 * 128 * 4 - 4))


if __name__ == '__main__':
    unittest.main()
