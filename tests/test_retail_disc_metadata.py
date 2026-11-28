# SPDX-License-Identifier: AGPL-3.0-only
"""Compare field/battle CD-boundary metadata to the original executable's FAT instructions."""
import os
import struct
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / 'tests'), str(ROOT / 'tests/fieldvm'), str(ROOT / 'tests/gearvm/retail')]
from retail_field_frame import Field, P, XenogearsDisc
from retail_battle_heap import Battle

IMAGE = Path(os.environ.get('XENO_TEST_DISC', ROOT / 'disc1.bin'))


@unittest.skipUnless(IMAGE.is_file(), 'owned disc required (XENO_TEST_DISC)')
class RetailDiscMetadataTest(unittest.TestCase):
    def test_field_and_battle_metadata_match_original_fat_queries(self):
        with XenogearsDisc(str(IMAGE)) as disc:
            fat = disc.read(24, 32768)
        for oracle in (Field(str(IMAGE), 1, [], field=4, entry=0), Battle(str(IMAGE), 4, 0, [0], [0], 1)):
            with self.subTest(oracle=type(oracle).__name__):
                oracle.call(0x80028470, 4, 0)
                file = 0xb9 + 2 * 2
                # Execute the original metadata helpers against the disc's actual FAT, then compare the boundary.
                saved = {at: oracle.stubs.pop(at, None) for at in (0x80028738, 0x800289d0)}
                oracle.cpu.mem_write(P(0x801d0000), fat)
                oracle.cpu.mem_write(P(0x8004fdf0), struct.pack('<I', 0x801d0000))
                oracle.cpu.mem_write(P(0x8004fe14), struct.pack('<I', oracle.base + 1))
                expected = [oracle.call(at, file) for at in saved]
                for at, handler in saved.items():
                    if handler is not None:
                        oracle.stubs[at] = handler
                # The real oracle has no boot-loaded FAT globals. A missing metadata handler must not pass by fallback.
                oracle.cpu.mem_write(P(0x8004fdf0), bytes(4))
                oracle.cpu.mem_write(P(0x8004fe14), bytes(4))
                self.assertEqual([oracle.call(at, file) for at in saved], expected)
                # The first helper is raw byte size, not 800288ec's word-rounded size (800287c0..800287e8).
                struct.pack_into('<i', modified := bytearray(fat), (oracle.base + file) * 7 + 3, 101)
                oracle.cpu.mem_write(P(0x801d0000), bytes(modified))
                oracle.cpu.mem_write(P(0x8004fdf0), struct.pack('<I', 0x801d0000))
                oracle.cpu.mem_write(P(0x8004fe14), struct.pack('<I', oracle.base + 1))
                handler = oracle.stubs.pop(0x80028738)
                self.assertEqual(oracle.call(0x80028738, file), 101)
                oracle.stubs[0x80028738] = handler
                entry = oracle.entries[oracle.base + file]
                oracle.entries[oracle.base + file] = (entry[0], 101)
                try:
                    self.assertEqual(oracle.call(0x80028738, file), 101)
                finally:
                    oracle.entries[oracle.base + file] = entry
                # The boundary uses the actual owned entry; the altered table above is only an instruction fixture.
                sector, size = oracle.entries[oracle.base + file]
                self.assertEqual(oracle.call(0x80028738, file), size & 0xffffffff)
                self.assertEqual(oracle.call(0x800289d0, file), sector)


if __name__ == '__main__':
    unittest.main()
