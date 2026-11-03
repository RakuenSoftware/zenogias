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
        struct.pack_into('<H',pose,6,1)
        struct.pack_into('<h',pose,18,events)
        compiler.poses,compiler.extra = [bytes(pose)],None
        return compiler

    def test_target_tracking_is_an_angular_rate_not_a_fixed_duration(self):
        compiler=self.compiler(bytes.fromhex('39 10 40 20 02 00'))
        compiler.rig.ANIMATION_RATE=30
        compiler.context={'actors':{'4':{'position':{'x':0,'y':0,'z':0}},'5':{'position':{'x':1,'y':0,'z':0}}}}
        compiler.target='5'
        command=compiler.compile()['catalog'][0]['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['type'],'actor.face_actor')
        self.assertEqual(command['args']['target'],'5')
        self.assertNotIn('ticks',command['args'])
        self.assertAlmostEqual(command['args']['rate'],16*30*6.283185307179586/4096)
        self.assertAlmostEqual(command['args']['distance_growth'],15)

    def test_pose_blend_and_wait_use_the_native_animation_barrier(self):
        program = self.compiler(bytes.fromhex('13 00 00 00 00 04 21 00 02 00')).compile()
        nodes = program['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['commands'],[dict(type='rig.animation',args=dict(actor='4',clips=['frame_0'],loop=True,blend_ticks=8,pose_transition=True,rotation_order='xyz'))])
        self.assertEqual(nodes['pc.0006']['transitions'][0]['commands'],[dict(type='rig.wait',args=dict(actor='4'),args_from=dict(mode=['rig_resources','4','wait_mode']),**{'await':True})])
        self.assertEqual(nodes['pc.0006.waiting']['transitions'][0]['action'],'event.complete')

    def test_timed_pose_effects_cannot_be_discarded(self):
        with self.assertRaisesRegex(ValueError,'timed Gear pose effects'):
            self.compiler(bytes.fromhex('11 00 00 00 02 00'),1).compile()

    def test_looping_pose_completion_cannot_be_approximated_by_a_timer(self):
        with self.assertRaisesRegex(ValueError,'looping Gear pose'):
            self.compiler(bytes.fromhex('11 00 00 01 21 00 02 00')).compile()

    def test_unknown_action_instructions_do_not_silently_complete(self):
        with self.assertRaisesRegex(ValueError,'unsupported opcode 7f'):
            self.compiler(bytes.fromhex('7f 00 02 00')).compile()

    def test_local_velocity_acceleration_and_source_wait(self):
        program=self.compiler(bytes.fromhex('4b00 4000 c0ff 8000 4d00 0000 0000 ffff 0100 0200 6d01 0200')).compile()
        nodes=program['catalog'][0]['nodes']
        velocity=nodes['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(velocity['type'],'actor.motion')
        self.assertEqual(velocity['args']['velocity'],[7.5,7.5,15])
        self.assertEqual(nodes['pc.0008']['transitions'][0]['commands'][0]['args']['acceleration'],[0,0,-7.03125])
        self.assertEqual(nodes['pc.0010']['transitions'][0]['commands'][0]['args']['ticks'],4)
        self.assertTrue(nodes['pc.0014']['transitions'][0]['effects'][0]['value'])

    def test_cinematic_cadence_scales_motion_and_waits_together(self):
        compiler=self.compiler(bytes.fromhex('4b00 4000 c0ff 8000 4d00 0000 0000 ffff 0100 0200 0200'))
        compiler.rig.ANIMATION_RATE=15
        nodes=compiler.compile()['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['commands'][0]['args']['velocity'],[3.75,3.75,7.5])
        self.assertEqual(nodes['pc.0008']['transitions'][0]['commands'][0]['args']['acceleration'],[0,0,-1.7578125])
        self.assertEqual(nodes['pc.0010']['transitions'][0]['commands'][0]['args']['ticks'],8)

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

    def test_relative_branch_can_skip_unreachable_instructions(self):
        program=self.compiler(bytes.fromhex('3200 0600 ff00 0200')).compile()
        nodes=program['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['to'],'pc.0006')
        self.assertNotIn('pc.0004',nodes)
        with self.assertRaisesRegex(ValueError,'Invalid Gear action branch'):
            self.compiler(bytes.fromhex('3200 ffff')).compile()

    def test_target_snapshot_branch_retains_both_native_paths(self):
        compiler=self.compiler(bytes.fromhex('7000 0a00 6f01 0100 0200 0200'))
        compiler.target='5'
        program=compiler.compile()
        branches=program['catalog'][0]['nodes']['pc.0000']['transitions']
        self.assertEqual([edge['to'] for edge in branches],['pc.0000.branch.0.waiting','pc.0004'])
        self.assertEqual(branches[0]['commands'][0]['args']['ticks'],2)
        self.assertEqual(program['catalog'][0]['nodes']['pc.0000.branch.0.waiting']['transitions'][0]['to'],'pc.000a')
        self.assertEqual(branches[0]['when']['value'],'5')
        self.assertEqual(branches[1]['when'],{'not':branches[0]['when']})

    def test_target_busy_wait_is_a_native_guard_instead_of_a_timer(self):
        compiler=self.compiler(bytes.fromhex('6eff 0100 0200'))
        compiler.target='5'
        edge=compiler.compile()['catalog'][0]['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['when'],dict(path=['rig_resources','5','busy'],op='ne',value=True))
        self.assertEqual(edge['commands'],[])

    def test_root_motion_is_bound_to_the_native_looping_clip(self):
        compiler=self.compiler(bytes.fromhex('1100 0001 0200'))
        pose=bytearray(24)
        struct.pack_into('<3H',pose,2,2,3,0)
        compiler.poses=[bytes(pose)+struct.pack('<hh2B',-1,0,255,0x32)+struct.pack('<2h',64,128)]
        command=compiler.compile()['catalog'][0]['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args']['clips'],['pose_0_loop'])
        self.assertEqual(command['args']['root_motion']['deltas'],[[0,0,0.125],[0,0,0.25]])
        self.assertEqual(command['args']['root_motion']['ticks_per_sample'],2)
        self.assertTrue(command['args']['loop'])

    def test_branch_cannot_enter_an_instruction_operand(self):
        compiler=self.compiler(bytes.fromhex('7000 0600 0100 0200 0200'))
        compiler.target='5'
        with self.assertRaisesRegex(ValueError,'overlaps an instruction'):
            compiler.compile()

    def test_pose_timeline_uses_native_waits_visibility_and_sound_assets(self):
        header=bytearray(24)
        struct.pack_into('<3H',header,2,10,3,0)
        struct.pack_into('<hI',header,18,3,30)
        events=bytes.fromhex('0000 0700 0100 0300 0501 0001 0201 0800 0700 0101')
        data=bytes(header)+struct.pack('<hh2B',-1,-1,255,255)+events
        rig=SimpleNamespace(resource='battle-weltall',scale=1.0,parts=lambda value:value,data2=[[[data]],b''],data1=[b'',b'',struct.pack('<2h',0,-1)])
        program=GearEventCompiler.pose_program(rig,0,0,loop=True,sound_variant=0)
        nodes=program['catalog'][0]['nodes']
        self.assertEqual(nodes['record.0']['transitions'][-1]['commands'][0]['type'],'rig.part_visible')
        self.assertFalse(nodes['record.0']['transitions'][-1]['commands'][0]['args']['visible'])
        self.assertEqual(nodes['record.1']['transitions'][-1]['commands'][0]['args']['ticks'],6)
        self.assertEqual(nodes['record.2']['transitions'][-1]['commands'][0]['args']['ticks'],10)
        self.assertEqual(nodes['finish']['transitions'][-1]['commands'][0]['args']['ticks'],4)
        self.assertEqual(nodes['finish.waiting']['transitions'][-1]['to'],'record.0')
        self.assertEqual(program['audio_requests'],[('gear_base_sound',1,'sound/gear.base.battle-weltall.1'),('gear_base_sound',2,'sound/gear.base.battle-weltall.2')])
        with self.assertRaisesRegex(ValueError,'sound context'):
            GearEventCompiler.pose_program(rig,0,0,loop=True,sound_variant=3)
        masked=bytearray(data)
        masked[40]=12
        rig.data2=[[[bytes(masked)]],b'']
        branches=GearEventCompiler.pose_program(rig,0,0,loop=True,sound_variant=0)['catalog'][0]['nodes']['record.1.emit']['transitions'][1:]
        self.assertEqual(branches[0]['when'],{'all':[dict(path=['pose','hit_type'],op='lt',value=6),{'not':dict(path=['pose','hit_type'],op='in',value=[2,3,4])}]})
        self.assertEqual(branches[1]['when'],{'not':branches[0]['when']})

    def test_unknown_timed_hit_effects_cannot_be_silently_omitted(self):
        header=bytearray(24)
        struct.pack_into('<3H',header,2,10,3,0)
        struct.pack_into('<hI',header,18,1,30)
        data=bytes(header)+struct.pack('<hh2B',-1,-1,255,255)+bytes.fromhex('0100 0800 000c 0c08 0901')
        rig=SimpleNamespace(resource='battle-weltall',scale=1.0,parts=lambda value:value,data2=[[[data]],b''],data1=[b'',b'',struct.pack('<2h',0,-1)])
        with self.assertRaisesRegex(ValueError,'effect type 8'):
            GearEventCompiler.pose_program(rig,0,0,loop=True,sound_variant=0)

    def test_camera_tracks_keep_actor_midpoint_height_and_relative_channels(self):
        compiler=self.compiler(bytes.fromhex('6800 6501 00f9 000c 0008 6701 0003 6020 0004 3807 0200'))
        compiler.target='5'
        compiler.context={'actors':{'4':{'position':dict(x=0,y=0,z=0),'height':8},'5':{'position':dict(x=4,y=0,z=0)}}}
        program=compiler.compile()
        nodes=program['catalog'][-1]['nodes']
        binding=nodes['pc.0002']['transitions'][0]['commands'][0]
        self.assertEqual(binding,dict(type='camera.bind',args=dict(component='target',actor='4',other_actor='5',height=4,ticks=12,mode='approach')))
        channel=nodes['pc.000a']['transitions'][0]['commands'][0]['args']
        self.assertEqual((channel['channel'],channel['start'],channel['end']),('distance',16,28.875))
        self.assertTrue(channel['relative_start'] and channel['relative_end'])

    def test_inline_timed_stream_skips_its_data_and_preserves_the_sound_cue(self):
        compiler=self.compiler(bytes.fromhex('6301 0c00 0400 0503 0001 0400 0200'))
        compiler.rig.resource='battle-weltall'
        program=compiler.compile()
        main=program['catalog'][-1]
        self.assertEqual(main['nodes']['pc.0000']['transitions'][0]['to'],'pc.000c')
        self.assertNotIn('pc.0004',main['nodes'])
        timeline=next(iter(program['timelines'].values()))
        self.assertEqual(timeline['catalog'][0]['nodes']['record.0']['transitions'][-1]['commands'][0]['args']['ticks'],8)
        self.assertEqual(timeline['audio_requests'],[('gear_base_sound',3,'sound/gear.base.battle-weltall.3'),('gear_base_sound',4,'sound/gear.base.battle-weltall.4')])

    def test_timer_callback_owns_its_wait_and_interrupts_the_main_barrier(self):
        compiler=self.compiler(bytes.fromhex('3601 0200 0a00 0100 0500 0200'))
        program=compiler.compile()
        observer,main=program['catalog']
        self.assertEqual(observer['enter_commands'][0]['args_from']['ticks'],['rig_resources','4','callbacks','timer','ticks'])
        self.assertTrue(observer['enter_commands'][0]['await'])
        callback=next(edge for edge in main['nodes']['pc.0006.waiting']['transitions'] if edge.get('cancel_wait'))
        self.assertEqual(callback['to'],'pc.000a')
        self.assertEqual(callback['commands'][0]['type'],'presentation.cancel_wait')
