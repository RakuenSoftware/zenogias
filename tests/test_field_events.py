"""Compiler contracts use synthetic source instructions; retail integration is local."""
import struct
import unittest
from asset_pipeline.field_events import FieldEventCompiler


def bundle(code):
    result = bytearray(0xc4)
    struct.pack_into('<I', result, 0x80, 1)
    return bytes(result) + code


class FieldEventsTests(unittest.TestCase):
    def test_unsupported_opcode_is_not_silently_skipped(self):
        with self.assertRaisesRegex(ValueError, 'unsupported opcode ff.*0x0000'):
            FieldEventCompiler(bundle(b'\xff')).compile()

    def test_truncated_operands_stop_installation(self):
        with self.assertRaisesRegex(ValueError, 'truncated operand'):
            FieldEventCompiler(bundle(b'\x26\x01')).compile()

    def test_translates_mutations_to_engine_operations(self):
        source = bundle(bytes.fromhex('35 00 04 03 00 40 3c 00 04 00'))
        program = FieldEventCompiler(source).compile()
        flow = program['catalog'][1]
        first = flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(first['effects'], [dict(op='set', path=['vars', '1024'], value=3)])
        self.assertEqual(first['to'], 'pc.0006')
        self.assertTrue(first['automatic'])
        self.assertEqual(first['source']['bytes'], '350004030040')
        self.assertNotIn('bytecode', program)

    def test_rejects_unverified_field_or_multi_actor_execution(self):
        with self.assertRaisesRegex(ValueError, 'verified'):
            FieldEventCompiler(bundle(b'\0'), field=4)
