# SPDX-License-Identifier: AGPL-3.0-only
"""Owned-disc regression for the frame oracle's pad queue.

Run with XENO_TEST_DISC=/path/to/disc1.bin python -m unittest discover -s tests -p 'test_*.py'.
"""
import os
import struct
import sys
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(ROOT), str(ROOT / 'tests'), str(ROOT / 'tests/fieldvm')]
from retail_field_frame import Field, P
from unicorn.mips_const import UC_MIPS_REG_SP

IMAGE = Path(os.environ.get('XENO_TEST_DISC', ROOT / 'disc1.bin'))


@unittest.skipUnless(IMAGE.is_file(), 'owned disc required (XENO_TEST_DISC)')
class RetailFieldPadTest(unittest.TestCase):
    def test_original_field_input_reads_press_hold_release_and_repress(self):
        f = Field(str(IMAGE), 10, [(0x20, 1), (0x20, 2), (0x20, 4)], field=4, entry=0)
        # Retail init's input masks, with no input-blocking activity, isolate the original sampling routine.
        for at in (0x800b217a, 0x800adb00):
            f.cpu.mem_write(P(at), struct.pack('<H', 0xffff))
        for frame, held, pressed in [(1, 0x20, 0x20), (2, 0x20, 0), (3, 0, 0), (4, 0x20, 0x20)]:
            f.frames = [{}] * frame
            f.cpu.reg_write(UC_MIPS_REG_SP, 0x801fe000)
            # Original 8007470c clears held input; 80074738 drains the sample queue. Stop before unrelated 8007ae78.
            f.cpu.emu_start(0x80074700, 0x80074858, count=10000)
            self.assertEqual(f.w32(0x800afe9c) & 0xffff, held, f'held at sample {frame}')
            self.assertEqual(f.w32(0x800c2694) & 0xffff, pressed, f'pressed at sample {frame}')
            self.assertEqual(f.w32(0x800c3900) & 0xffff, pressed, f'repeat at sample {frame}')
            self.assertEqual(f.w32(0x800afea0) & 0xffff, 0, 'port 2 stays idle')

    def test_repeat_matches_original_sample_producer(self):
        pads = [(0x1000, n) for n in range(1, 41)] + [(0x1000, 42)]
        f = Field(str(IMAGE), 50, pads, field=4, entry=0)
        for frame in range(1, 44):
            held = 0x1000 if frame <= 40 or frame == 42 else 0
            f.frames = [{}] * frame
            f.vblank = frame
            f.cpu.mem_write(P(0x80059570), struct.pack('<H', held))
            f.cpu.mem_write(P(0x80059488), struct.pack('<I', frame))
            # Execute the original producer; its previous-held and delay records persist across samples.
            f.cpu.emu_start(0x800359d4, 0x80035a60, count=1000)
            expected = (f.w32(0x8005948c) & 0xffff, f.w32(0x800594a4) & 0xffff)
            f.pad_sample(f.cpu)
            self.assertEqual((f.w32(0x8005948c) & 0xffff, f.w32(0x800594a4) & 0xffff), expected, f'sample {frame}')


if __name__ == '__main__':
    unittest.main()
