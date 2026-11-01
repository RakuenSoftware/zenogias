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
            FieldEventCompiler(bundle(b'\0'), field=20)

    def test_script_requests_distinguish_start_from_completion(self):
        for opcode, joined in [(8, 'running'), (9, 'completed')]:
            compiled = FieldEventCompiler(bundle(bytes([opcode, 0, 4, 0])), field=4).compile()
            node = compiled['flow']['nodes']['pc.0000.joining']
            self.assertEqual(node['transitions'][0]['when']['path'], ['requests', '0.4', joined])

    def test_dialogue_open_and_wait_are_distinct_operations(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('f5 00 00 41 9c 00')), field=4, dialogs=[dict(text='Fixture')]).compile()['flow']
        opened = flow['nodes']['pc.0000']['transitions'][0]
        self.assertFalse(opened['commands'][0]['await'])
        waiting = flow['nodes']['pc.0004']['transitions'][0]
        self.assertEqual(waiting['commands'][0]['type'], 'dialogue.wait')
        self.assertTrue(waiting['commands'][0]['await'])

    def test_polling_cycle_yields_without_delaying_an_acyclic_jump(self):
        loop = FieldEventCompiler(bundle(bytes.fromhex('01 00 00')), field=4).compile()['flow']
        edge = loop['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'], [dict(type='wait', args=dict(ticks=1), **{'await':True})])
        barrier = loop['nodes'][edge['to']]['transitions'][0]
        self.assertEqual(barrier['action'], 'event.complete')
        self.assertEqual(barrier['to'], 'pc.0000')
        straight = FieldEventCompiler(bundle(bytes.fromhex('01 03 00 00')), field=4).compile()['flow']
        self.assertEqual(straight['nodes']['pc.0000']['transitions'][0]['commands'], [])

    def test_camera_axes_and_native_units_are_converted_at_installation(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('63 40 00 80 00 c0 ff e0 00')), field=4).compile()['flow']
        edge = flow['nodes']['pc.0000']['transitions'][0]
        values = {op['path'][-1]:op['value'] for op in edge['effects']}
        self.assertEqual(values, dict(x=1, z=2, y=1))
        self.assertEqual(edge['commands'][0]['type'], 'camera.point')

    def test_absent_party_placeholders_end_without_spawning_a_character(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('16 02 80 00')), field=4).compile()['flow']
        present, absent = flow['nodes']['pc.0000']['transitions']
        self.assertEqual(present['when'], dict(path=['party'],op='contains',value=2))
        self.assertEqual(absent['end'], 'absent_party')
        self.assertEqual(absent['commands'], [dict(type='actor.visible',args=dict(actor='0',visible=False))])
        requested = FieldEventCompiler(bundle(bytes.fromhex('09 00 04 00')), field=4).compile()['flow']
        skipped = requested['nodes']['pc.0000']['transitions'][1]
        self.assertEqual(skipped['when'], dict(path=['entities','0','enabled'],value=False))
        self.assertNotIn('effects', skipped)
