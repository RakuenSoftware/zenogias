# SPDX-License-Identifier: AGPL-3.0-only
"""Source-proven CD mode and backpressure, with no physical seek/delivery timing model."""
import os
import struct
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / 'tests'), str(ROOT / 'tests/fieldvm'), str(ROOT / 'tests/gearvm/retail')]
from retail_field_frame import Field, P
from retail_battle_heap import Battle
from unicorn import UC_HOOK_CODE

IMAGE = Path(os.environ.get('XENO_TEST_DISC', ROOT / 'disc1.bin'))


def controls(oracle):
    calls = []

    def observe(cpu, address, size, user):
        command, parameter = oracle.a(0), oracle.a(1)
        args = bytes(cpu.mem_read(P(parameter), 3)) if parameter else b''
        calls.append((command, args))

    oracle.cpu.hook_add(UC_HOOK_CODE, observe, begin=0x8004111c, end=0x8004111c)
    return calls


@unittest.skipUnless(IMAGE.is_file(), 'owned disc required (XENO_TEST_DISC)')
class RetailCdModeTest(unittest.TestCase):
    def test_partial_boots_run_original_setmode_default(self):
        for oracle in (Field(str(IMAGE), 1, [], field=4, entry=0), Battle(str(IMAGE), 4, 0, [0], [0], 1)):
            with self.subTest(oracle=type(oracle).__name__):
                calls = controls(oracle)
                oracle.boot_state() if isinstance(oracle, Field) else oracle.boot()
                # 800282ec passes a0 to 8002a428; 8002a47c emits Setmode (0e) with that byte.
                self.assertTrue(any(command == 0x0e and args[0] == 0xa0 for command, args in calls))
                self.assertEqual(oracle.cpu.mem_read(P(0x80059f18), 1), b'\xa0')

    def test_original_full_ring_recovers_without_consuming_a_sector(self):
        oracle = Field(str(IMAGE), 1, [], field=4, entry=0)
        calls = controls(oracle)
        oracle.call(0x8002a428, 0xa0)
        response = oracle.call(0x80031bdc, 16, 0)
        oracle.cpu.mem_write(P(response), bytes(16))

        def complete():
            # An explicit completion-code-2 fixture drives the original callback. There are no elapsed-time claims.
            for _ in range(8):
                if oracle.w32(0x8004fe1c) == 0:
                    return
                oracle.call(0x8002a68c, 2, response)
            self.fail('original CD completion sequence did not finish')

        complete()
        oracle.call(0x80028470, 4, 0)
        ring = oracle.call(0x8002a260, 4, 1)
        self.assertEqual(oracle.call(0x80029eb0, 0xbd, ring, 0, 0), 0)
        location = next(args for command, args in reversed(calls) if command == 2)
        complete()
        self.assertEqual(oracle.cpu.mem_read(P(0x80059f18), 1), b'\xa0')
        for slot in range(4):
            oracle.cpu.mem_write(P(ring + 4 + 8 * slot), struct.pack('<H', 1))
        remaining = oracle.w32(0x8004fdf8)
        mark = len(calls)
        # Original data-ready callback: all ring records are held, so enter recovery (8002b6a4..8002b88c).
        oracle.call(0x8002b5d0, 1, response)
        self.assertEqual(oracle.w32(0x8004fe1c), 10)
        self.assertEqual(oracle.w32(0x8004fdf8), remaining)
        complete()
        self.assertEqual([command for command, _ in calls[mark:]], [1, 0x13, 9, 2, 6])
        self.assertEqual(next(args for command, args in calls[mark:] if command == 2), location)
        self.assertEqual(oracle.w32(0x8004fdf8), remaining)


if __name__ == '__main__':
    unittest.main()
