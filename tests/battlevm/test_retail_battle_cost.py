# SPDX-License-Identifier: AGPL-3.0-only
"""Persistence checks for the long-running retail battle cost oracle (no disc or emulator run)."""
import json
import struct
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

from retail_battle_cost import Cost, save_trace


class TracePersistenceTests(unittest.TestCase):
    def setUp(self):
        self.directory = tempfile.TemporaryDirectory()
        self.addCleanup(self.directory.cleanup)
        self.path = Path(self.directory.name) / 'cost.json'
        self.battle = SimpleNamespace(field=2, formation=1, party=[0], mounted=[1], irq_cycles=1500,
                                      frames_wanted=1400, log=[{'frame': 25, 'blank': 41}], marks=[])

    def test_partial_and_finished_runs_are_distinguishable(self):
        save_trace(self.battle, self.path, status='running')
        partial = json.loads(self.path.read_text())
        self.assertEqual((partial['status'], partial['requested_frames']), ('running', 1400))
        self.assertEqual(partial['clock'], 'estimated_cpu_gpu_cycles')
        self.assertEqual(partial['frames'], self.battle.log)
        self.battle.log.append({'frame': 1400, 'blank': 1880})
        save_trace(self.battle, self.path, status='complete')
        final = json.loads(self.path.read_text())
        self.assertEqual(final['status'], 'complete')
        self.assertEqual(len(final['frames']), 2)
        self.assertFalse(self.path.with_name('cost.json.tmp').exists())

    def test_failed_run_keeps_partial_frames_and_failure_reason(self):
        save_trace(self.battle, self.path, status='failed', error=RuntimeError('unmapped read at 800be790'))
        result = json.loads(self.path.read_text())
        self.assertEqual(result['status'], 'failed')
        self.assertEqual(result['error'], 'unmapped read at 800be790')
        self.assertEqual(result['frames'], self.battle.log)

    def test_interrupted_serialization_keeps_previous_checkpoint(self):
        save_trace(self.battle, self.path, status='running')
        before = self.path.read_bytes()
        with patch('retail_battle_cost.json.dump', side_effect=OSError('disk full')):
            with self.assertRaisesRegex(OSError, 'disk full'):
                save_trace(self.battle, self.path, status='running')
        self.assertEqual(self.path.read_bytes(), before)


class ShakeTraceTests(unittest.TestCase):
    def test_shake_uses_three_signed_halfwords_without_adjacent_stack_data(self):
        battle = Cost.__new__(Cost)
        battle.a = lambda n: (0x801ffe00, 7)[n]
        marks = []
        battle.mark = lambda *args: marks.append(args)
        memory = SimpleNamespace(mem_read=lambda address, size: self.read_vector(address, size))
        battle.on_shake(memory)
        self.assertEqual(marks, [('shake', -3, 4, -32768, 7)])

    def read_vector(self, address, size):
        self.assertEqual((address, size), (0x1ffe00, 6))
        return struct.pack('<3h', -3, 4, -32768)


if __name__ == '__main__':
    unittest.main()
