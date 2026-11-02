"""Synthetic Gear program contracts, independent of retail meshes and text."""
import struct
from types import SimpleNamespace
import unittest
from asset_pipeline.gear_events import GearEventCompiler


class GearEventsTests(unittest.TestCase):
    def compiler(self,code,events=0):
        compiler = GearEventCompiler.__new__(GearEventCompiler)
        compiler.code = code
        compiler.rig = SimpleNamespace(default_pose=0,scale=0.125,data1=[b'',b'',struct.pack('<4h',0,-1,-1,0)])
        compiler.action,compiler.actor,compiler.bank = 85,'4',None
        compiler.initial_bank = None
        compiler.target = None
        compiler.id = 'gear.4.action.85'
        pose = bytearray(24)
        struct.pack_into('<H',pose,2,12)
        struct.pack_into('<h',pose,18,events)
        compiler.poses,compiler.extra = [bytes(pose)],None
        return compiler

    def test_pose_blend_and_wait_use_the_native_animation_barrier(self):
        program = self.compiler(bytes.fromhex('13 00 00 00 00 04 21 00 02 00')).compile()
        nodes = program['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['commands'],[dict(type='rig.animation',args=dict(actor='4',clips=['frame_0'],loop=True,blend_ticks=8))])
        self.assertEqual(nodes['pc.0006']['transitions'][0]['commands'],[dict(type='rig.wait',args=dict(actor='4'),args_from=dict(mode=['rig_resources','4','wait_mode']),**{'await':True})])
        self.assertEqual(nodes['pc.0006.waiting']['transitions'][0]['action'],'event.complete')

    def test_timed_pose_effects_cannot_be_discarded(self):
        with self.assertRaisesRegex(ValueError,'timed Gear pose effects'):
            self.compiler(bytes.fromhex('11 00 00 00 02 00'),1).compile()

    def test_looping_pose_completion_cannot_be_approximated_by_a_timer(self):
        with self.assertRaisesRegex(ValueError,'looping Gear pose'):
            self.compiler(bytes.fromhex('11 00 00 01 21 00 02 00')).compile()

    def test_unknown_action_instructions_do_not_silently_complete(self):
        with self.assertRaisesRegex(ValueError,'unsupported opcode 70'):
            self.compiler(bytes.fromhex('70 00 02 00')).compile()

    def test_local_velocity_acceleration_and_source_wait(self):
        program=self.compiler(bytes.fromhex('4b00 4000 c0ff 8000 4d00 0000 0000 ffff 0100 0200 6d01 0200')).compile()
        nodes=program['catalog'][0]['nodes']
        velocity=nodes['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(velocity['type'],'actor.motion')
        self.assertEqual(velocity['args']['velocity'],[7.5,7.5,15])
        self.assertEqual(nodes['pc.0008']['transitions'][0]['commands'][0]['args']['acceleration'],[0,0,-7.03125])
        self.assertEqual(nodes['pc.0010']['transitions'][0]['commands'][0]['args']['ticks'],4)
        self.assertTrue(nodes['pc.0014']['transitions'][0]['effects'][0]['value'])

    def test_timed_records_preserve_same_frame_order_and_exact_boundaries(self):
        data=bytes.fromhex('0000 0700 1e01 0000 0501 0c02 0202 0b00 0800 000c 0c08 0901')
        records,end=GearEventCompiler.timed_events(data,0,3)
        self.assertEqual(end,len(data))
        self.assertEqual([record['type'] for record in records],[7,5,8])
        self.assertEqual([record['frame'] for record in records],[0,0,11])
        self.assertEqual(records[0]['bone'],30)
        self.assertTrue(records[0]['visible'])
        self.assertEqual(records[1]['bank_selector'],2)
        self.assertEqual(records[2]['reactions'],[12,12,8,9,1])

    def test_bone_visibility_selects_geometry_without_hiding_child_bones(self):
        program=self.compiler(bytes.fromhex('2300 0100 2301 0200 0200')).compile()
        nodes=program['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['commands'],[dict(type='rig.part_visible',args=dict(actor='4',part='Part0',visible=False))])
        self.assertEqual(nodes['pc.0004']['transitions'][0]['commands'],[],'A bone without geometry has no visible part')

    def test_timed_records_reject_unknown_truncated_and_reordered_input(self):
        for data,count in [(bytes.fromhex('0000 0a00'),1),(bytes.fromhex('0000 0100'),1),(bytes.fromhex('0200 0700 0101 0100 0700 0100'),2)]:
            with self.assertRaises(ValueError):GearEventCompiler.timed_events(data,0,count)
