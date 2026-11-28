# SPDX-License-Identifier: AGPL-3.0-only
"""Original tagged cleanup must operate on the same heap as field allocations."""
import os
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / 'tests'), str(ROOT / 'tests/fieldvm')]
from retail_field_frame import Field, GP, BSS, HEAP1

IMAGE = Path(os.environ.get('XENO_TEST_DISC', ROOT / 'disc1.bin'))


@unittest.skipUnless(IMAGE.is_file(), 'owned disc required (XENO_TEST_DISC)')
class RetailFieldHeapTest(unittest.TestCase):
    def test_boot_locks_text_at_top_before_field_module_restarts_heap(self):
        f = Field(str(IMAGE), 1, [], field=4, entry=0)
        f.boot_state()
        data = f.w32(GP + 0x1b0)
        self.assertEqual(data, BSS[1] + 12)
        locked = []
        for _ in range(100):
            flags = f.w32(data - 4)
            if flags & 0x02000000:
                locked.append(data)
            if flags >> 21 & 15 == 1:
                break
            data = f.w32(data - 8)
        else:
            self.fail('original boot/module heap chain did not terminate')
        self.assertEqual(len(locked), 2)
        self.assertTrue(all(0x801f0000 < address < HEAP1 for address in locked))
        # 335f4 retains the member-pointer table, four bytes after its block's member count.
        self.assertIn(f.w32(0x80059360) - 4, locked)

    def test_original_tagged_cleanup_retains_other_tags_and_locked_blocks(self):
        f = Field(str(IMAGE), 1, [], field=4, entry=0)
        f.call(0x80032498, 3)
        first = f.call(0x80031bdc, 64, 0)
        f.call(0x80032498, 4)
        other = f.call(0x80031bdc, 64, 0)
        f.call(0x80032498, 3)
        locked = f.call(0x80031bdc, 64, 0)
        f.call(0x800320a4, locked)
        # Field retirement 80070310 calls this original tagged-free routine, not individual frees.
        f.call(0x8003218c, 3)

        def blocks():
            result = {}
            data = f.w32(GP + 0x1b0)
            for _ in range(100):
                flags = f.w32(data - 4)
                result[data] = flags
                if (flags >> 21 & 15) == 1:
                    return result
                data = f.w32(data - 8)
            self.fail('original heap chain did not terminate')

        rows = blocks()
        self.assertEqual(rows.get(first, 0) >> 21 & 15, 0)
        self.assertEqual(rows[other] >> 21 & 15, 4)
        self.assertEqual(rows[locked] >> 21 & 15, 3)
        self.assertTrue(rows[locked] & 0x02000000)
        self.assertEqual(f.call(0x800320e8, locked), 0xffffffff)
        f.call(0x800320b8, locked)
        f.call(0x8003218c, 3)
        self.assertFalse(any(flags >> 21 & 15 == 3 for flags in blocks().values()))
        self.assertEqual(blocks()[other] >> 21 & 15, 4)


if __name__ == '__main__':
    unittest.main()
