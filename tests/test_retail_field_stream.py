# SPDX-License-Identifier: AGPL-3.0-only
"""Owned-disc regression for the original field stream initializer's FAT queries."""
import os
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / 'tests'), str(ROOT / 'tests/fieldvm')]
from retail_field_frame import Field

IMAGE = Path(os.environ.get('XENO_TEST_DISC', ROOT / 'disc1.bin'))


@unittest.skipUnless(IMAGE.is_file(), 'owned disc required (XENO_TEST_DISC)')
class RetailFieldStreamTest(unittest.TestCase):
    def test_original_stream_setup_accepts_owned_fat_metadata(self):
        f = Field(str(IMAGE), 1, [], field=4, entry=0)
        f.call(0x80028470, 4, 0)
        # A real texture stream; no synthetic sectors, file size or address values.
        file = 0xb9 + 2 * 2
        sector, size = f.entries[f.base + file]
        self.assertGreater(size, 0)
        self.assertEqual(f.call(0x80028738, file), size)
        self.assertEqual(f.call(0x800289d0, file), sector)
        ring = f.call(0x8002a260, 4, 1)
        # The actual retail initializer previously returned -3 at 80029f3c because its raw-size query saw zero.
        self.assertEqual(f.call(0x80029eb0, file, ring, 0, 0), 0)
        self.assertEqual(f.w32(0x8004fe08), ring + 0x24 + 4 * 8)
        self.assertEqual(f.w32(0x8004fe2c), ring + 4)
        self.assertEqual(f.w32(0x8004fe40), 4)
        self.assertEqual(f.w32(0x8004fdf8), (size + 3) & ~3)
        self.assertEqual(f.w32(0x8004fdfc), 1)


if __name__ == '__main__':
    unittest.main()
