"""Synthetic Gear program contracts, independent of retail meshes and text."""
import math
import struct
from types import SimpleNamespace
import unittest
from asset_pipeline.gear_events import GearEventCompiler


class GearEventsTests(unittest.TestCase):
    def test_invocation_recipient_and_target_have_independent_source_selectors(self):
        for recipient,destination in ((0xfd,'4'),(0xfe,'3'),(0xff,'5'),(0,'0')):
            for selector,target in ((0xfd,'4'),(0xfe,'3'),(0xff,destination),(0,'0')):
                compiler=self.compiler(bytes((0x14,recipient,selector,38,2,0)));compiler.target='5';compiler.origin='3'
                command=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands'][0]
                self.assertEqual(command['args'],dict(actor=destination,origin='3',target=target,attack_target='5',script_actor=target,action=38,tail=recipient==0xfd))

    def test_last_pose_sample_can_publish_its_event_without_an_extra_wait(self):
        rig=SimpleNamespace(data1=[b'',b'',struct.pack('<2h',0,-1)],ANIMATION_RATE=30)
        records=[dict(type=7,frame=3,bone=1,visible=False)]
        program=GearEventCompiler.timeline_program(rig,records,3,'4',sound_variant=0,identifier='last.sample')
        nodes=program['catalog'][0]['nodes']
        self.assertEqual(nodes['record.0']['transitions'][0]['commands'][0]['args']['ticks'],6)
        self.assertEqual(nodes['record.0.emit']['transitions'][0]['commands'][0]['type'],'rig.part_visible')
        self.assertEqual(nodes['finish']['transitions'],[dict(automatic=True,end='complete')])
        with self.assertRaisesRegex(ValueError,'outside its pose timeline'):
            GearEventCompiler.timeline_program(rig,records,3,'4',loop=True,sound_variant=0,identifier='last.sample')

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

    def test_zero_holds_for_callbacks_and_counted_loops_use_typed_counters(self):
        compiler=self.compiler(bytes.fromhex('37 01 06 00 00 00 30 05 00 00 01 00 02 00 31 00 f8 ff 02 00'))
        program=compiler.compile();flow=program['catalog'][-1]
        self.assertEqual(flow['nodes']['pc.0004']['transitions'][0]['when'],{'not':{}})
        self.assertEqual(program['callback_targets']['ground'],[6])
        self.assertEqual(program['world']['gear_instances'][compiler.id]['loop_counters'],[0])
        edge=flow['nodes']['pc.000e']['transitions'][0]
        self.assertEqual(edge['when'],dict(path=['gear_instances',compiler.id,'loop_counters','0'],op='lt',value=4))
        self.assertEqual(edge['to'],'pc.000a')
        callback=program['catalog'][0]['enter_commands'][0]
        self.assertEqual(callback['type'],'actor.motion_wait');self.assertEqual(callback['args']['sample_period'],2)

    def test_explicit_root_translation_preserves_world_units_and_relative_mode(self):
        for mode,relative in ((1,False),(0x61,True)):
            compiler=self.compiler(bytes([0x62,mode])+struct.pack('<4h',0,64,128,-192)+bytes.fromhex('02 00'))
            command=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands'][0]
            self.assertEqual(command,dict(type='actor.position',args=dict(actor='4',position=dict(x=1,y=-2,z=-3),relative=relative)))

    def test_native_damage_result_branch_normalizes_the_retail_packet_kinds(self):
        for kind,normalized in ((-1,4),(0,0),(1,0),(2,5),(3,5),(4,4),(5,5),(6,4),(7,4)):
            for selector in (0,4,5):
                compiler=self.compiler(bytes([0x3e,selector,6,0,2,0,2,0]));compiler.context={'damage_type':kind}
                program=compiler.compile();edge=program['catalog'][-1]['nodes']['pc.0000']['transitions'][0]
                self.assertEqual(edge['to'],'pc.0006' if normalized==selector else 'pc.0004')
        compiler=self.compiler(bytes.fromhex('3f 00 02 00'));compiler.context={'damage_type':0}
        edge=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='add',path=['battle','display','requested'],value=1)])

    def test_damage_branch_selector_8_tests_the_recipient_rig_flag_not_the_result(self):
        # Retail 800acb50..800acb94: taken only when every recipient is a Gear whose rig flag word has bit 2.
        for flags,rig,taken in ((2,'gear',True),(0,'gear',False),(6,'gear',True),(2,None,False)):
            for kind in (0,4,5):
                compiler=self.compiler(bytes([0x3e,8,6,0,2,0,2,0]));compiler.target='5'
                compiler.context={'damage_type':kind,'actors':{'5':dict(rig=rig,rig_flags=flags,position=dict(x=0,y=0,z=0))}}
                edge=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]
                self.assertEqual(edge['to'],'pc.0006' if taken else 'pc.0004')
        compiler=self.compiler(bytes([0x3e,8,6,0,2,0,2,0]));compiler.target='5';compiler.context={'damage_type':0,'actors':{'5':dict(rig='gear',position=dict(x=0,y=0,z=0))}}
        with self.assertRaisesRegex(ValueError,'rig flags'):compiler.compile()
        compiler=self.compiler(bytes([0x3e,9,6,0,2,0,2,0]));compiler.context={'damage_type':0}
        with self.assertRaisesRegex(ValueError,'damage branch profile'):compiler.compile()

    def test_busy_flag_follows_the_gear_selected_by_op_1f(self):
        # Retail 800add4c writes +38h of the object OP1F selected (s4).
        compiler=self.compiler(bytes.fromhex('1fff 6d01 1ffd 6d00 0200'));compiler.target='5'
        compiler.context={'actors':{'4':dict(rig='gear',position=dict(x=0,y=0,z=0)),'5':dict(rig='gear',position=dict(x=0,y=0,z=0))}}
        nodes=compiler.compile()['catalog'][-1]['nodes']
        self.assertEqual(nodes['pc.0002']['transitions'][0]['effects'],[dict(op='set',path=['rig_resources','5','busy'],value=True)])
        self.assertEqual(nodes['pc.0006']['transitions'][0]['effects'],[dict(op='set',path=['rig_resources','4','busy'],value=False)])
        # Retail 800ace34 stores the altitude mode at +36 of the selected object; 800ac520 rebuilds its matrices.
        compiler=self.compiler(bytes.fromhex('1fff 4801 2700 1ffd 4800 0200'));compiler.target='5';compiler.context={'actors':{'4':dict(rig='gear',position=dict(x=0,y=0,z=0)),'5':dict(rig='gear',position=dict(x=0,y=0,z=0))}}
        nodes=compiler.compile()['catalog'][-1]['nodes']
        self.assertEqual(nodes['pc.0002']['transitions'][0]['commands'],[dict(type='rig.terrain_follow',args=dict(actor='5',enabled=False))])
        self.assertEqual(nodes['pc.0008']['transitions'][0]['commands'],[dict(type='rig.terrain_follow',args=dict(actor='4',enabled=True))])
        compiler=self.compiler(bytes.fromhex('1fff 4100 0000 0000 0000 0200'));compiler.target='5';compiler.context={'actors':{'4':dict(rig='gear',position=dict(x=0,y=0,z=0)),'5':dict(rig='gear',position=dict(x=0,y=0,z=0))}}
        with self.assertRaisesRegex(ValueError,'selected foreign Gear'):compiler.compile()

    def test_home_placement_moves_the_gear_selected_by_op_1f(self):
        # Retail 800acfd8 writes the X/Z of s4, the object OP1F selected, from the literal slot's home (Gigafoot
        # action 34 places its hidden half: 1f 04, 4a 03, 1f fd, 4a 03).
        compiler=self.compiler(bytes.fromhex('1f05 4a04 1ffd 4a04 0200'))
        compiler.context={'actors':{'4':dict(rig='gear',position=dict(x=0,y=0,z=0)),'5':dict(rig='gear',position=dict(x=0,y=0,z=0))}}
        nodes=compiler.compile()['catalog'][-1]['nodes']
        moved=[command['args']['actor'] for node in nodes.values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.position']
        self.assertEqual(moved,['5','4'])
        compiler=self.compiler(bytes.fromhex('1f05 4afd 0200'));compiler.context={'actors':{'4':dict(rig='gear',position=dict(x=0,y=0,z=0)),'5':dict(rig='gear',position=dict(x=0,y=0,z=0))}}
        with self.assertRaisesRegex(ValueError,'selected foreign Gear'):compiler.compile()

    def test_timed_hit_cue_preserves_record_boundary_and_native_display_owner(self):
        source=struct.pack('<hBB',7,6,15)+struct.pack('<hBBBB',8,7,0,0,1)
        records,end=GearEventCompiler.timed_events(source,0,2)
        self.assertEqual(end,len(source));self.assertEqual([r['type'] for r in records],[6,7])
        rig=SimpleNamespace(data1=[b'',b'',b''])
        program=GearEventCompiler.timeline_program(rig,records,10,'4',sound_variant=0,context={'damage_type':0},identifier='test.hit')
        edge=program['catalog'][0]['nodes']['record.0.emit']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='add',path=['battle','display','requested'],value=1)])
        with self.assertRaisesRegex(ValueError,'hit display'):
            GearEventCompiler.timeline_program(rig,records,10,'4',sound_variant=0,identifier='test.hit')

    def test_native_defeat_branch_uses_the_current_actions_actual_mask(self):
        compiler=self.compiler(bytes.fromhex('3b 00 06 00 02 00 02 00'));compiler.context={'damage_type':0}
        edges=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions']
        self.assertEqual(edges[0]['when'],dict(path=['battle','action_defeated_mask'],op='mask',value=16))
        self.assertEqual(edges[0]['to'],'pc.0006');self.assertEqual(edges[1]['to'],'pc.0004')

    def test_terrain_altitude_mode_uses_the_native_actor_grounding_owner(self):
        program=self.compiler(bytes.fromhex('48 00 02 00')).compile()
        self.assertEqual(program['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands'],[dict(type='rig.terrain_follow',args=dict(actor='4',enabled=True))])
        free=self.compiler(bytes.fromhex('48 01 02 00')).compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands']
        self.assertEqual(free,[dict(type='rig.terrain_follow',args=dict(actor='4',enabled=False))])

    def test_target_tracking_is_an_angular_rate_not_a_fixed_duration(self):
        compiler=self.compiler(bytes.fromhex('39 10 40 20 02 00'))
        compiler.rig.ANIMATION_RATE=30
        compiler.context={'actors':{'4':{'position':{'x':0,'y':0,'z':0}},'5':{'position':{'x':1,'y':0,'z':0}}}}
        compiler.target='5'
        command=compiler.compile()['catalog'][0]['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['type'],'actor.face_point')
        self.assertEqual(command['args_from']['position'],['rig_resources','4','anchor'])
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

    def test_looping_pose_completion_waits_for_the_next_wrap_of_its_cycle(self):
        # The fixture pose lasts 12 samples; a looping track wraps on that update.
        nodes=self.compiler(bytes.fromhex('11 00 00 01 21 00 02 00')).compile()['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0004']['transitions'][0]['commands'],[dict(type='wait',args=dict(ticks=24),**{'await':True})])
        self.assertEqual(nodes['pc.0004.waiting']['transitions'][0]['to'],'pc.0006')
        nodes=self.compiler(bytes.fromhex('11 00 00 01 01 00 05 00 21 00 02 00')).compile()['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0008']['transitions'][0]['commands'][0]['args'],dict(ticks=14))
        with self.assertRaisesRegex(ValueError,'looping Gear pose'):
            # A frame wait of exactly one cycle ends on the wrap itself.
            self.compiler(bytes.fromhex('11 00 00 01 01 00 0c 00 21 00 02 00')).compile()

    def test_looping_pose_completion_needs_a_measured_phase(self):
        for code in ('11 00 00 01 21 fe 21 00 02 00','11 00 00 01 0a 00 21 00 02 00','11 00 00 01 36 01 04 00 06 00 21 00 02 00'):
            with self.assertRaisesRegex(ValueError,'looping Gear pose'):
                self.compiler(bytes.fromhex(code)).compile()

    def test_camera_wait_samples_the_tracks_carrying_its_tag_once_per_camera_step(self):
        code='68 00 67 01 01 00 00 08 00 00 00 00 67 01 00 03 00 0c 00 00 00 00 69 00 69 01 69 02 02 00'
        nodes=self.compiler(bytes.fromhex(code)).compile()['catalog'][0]['nodes']
        self.assertEqual([nodes[key]['transitions'][0]['commands'] for key in ('pc.0016','pc.0018','pc.001a')],[[dict(type='camera.wait',args=dict(components=[],frame_group=tag,period=2),**{'await':True})] for tag in (0,1,2)])
        self.assertEqual(nodes['pc.001a.waiting']['transitions'][0]['to'],'pc.001c')
        # Camera durations are 30 Hz steps: eight steps are sixteen presentation ticks, and the wait tag names the track.
        self.assertEqual({key:nodes['pc.0002']['transitions'][0]['commands'][0]['args'][key] for key in ('ticks','period','group','mode')},dict(ticks=16,period=2,group=1,mode='approach'))
        self.assertEqual({key:nodes['pc.000c']['transitions'][0]['commands'][0]['args'][key] for key in ('ticks','period','group')},dict(ticks=24,period=2,group=0))

    def test_camera_wait_keeps_the_pose_phase_only_for_tracks_of_literal_length(self):
        # A linear distance track of four steps, then a looping 12-sample pose: the wait takes the track's eight
        # ticks, so the pose wraps sixteen ticks later. An approach track ends when it converges, which is not
        # known at installation, so a pose wait behind it has no measured phase.
        nodes=self.compiler(bytes.fromhex('68 00 67 00 00 03 00 04 00 00 00 00 11 00 00 01 69 00 21 00 02 00')).compile()['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0012']['transitions'][0]['commands'],[dict(type='wait',args=dict(ticks=16),**{'await':True})])
        with self.assertRaisesRegex(ValueError,'looping Gear pose'):
            self.compiler(bytes.fromhex('68 00 67 01 00 03 00 04 00 00 00 00 11 00 00 01 69 00 21 00 02 00')).compile()
        # Tracks of another tag do not hold the wait: one camera step.
        nodes=self.compiler(bytes.fromhex('68 00 67 00 01 03 00 04 00 00 00 00 11 00 00 01 69 00 21 00 02 00')).compile()['catalog'][0]['nodes']
        self.assertEqual(nodes['pc.0012']['transitions'][0]['commands'][0]['args'],dict(ticks=22))

    def test_camera_wait_needs_every_track_since_the_frame_began(self):
        for code in ('69 00 02 00','67 01 00 03 00 0c 00 00 00 00 69 00 02 00','68 00 67 01 00 03 00 0c 00 00 00 00 0f 00 69 00 02 00'):
            with self.assertRaisesRegex(ValueError,'camera wait'):
                self.compiler(bytes.fromhex(code)).compile()

    def bone_track(self,code,bones=2):
        compiler=self.compiler(bytes.fromhex(code))
        # Bone 1 is a root part; every further bone hangs off the one before it.
        compiler.rig.data1=[b'',b'',b''.join(struct.pack('<2h',0,bone-1) for bone in range(bones))]
        compiler.context={'actors':{'4':{'position':dict(x=0,y=0,z=0),'height':8}}}
        return compiler

    def test_bone_transform_track_spins_the_detached_part_on_the_pose_clock(self):
        # Clawknight action 39: bone 42, rotation, kind 2, repeat; 0x40/4096 turn per step^2 about X for 16 steps.
        nodes=self.bone_track('1d 2a 00 02 00 01 00 00 00 00 00 00 40 00 00 00 00 00 10 00 02 00',42).compile()['catalog'][-1]['nodes']
        command,=nodes['pc.0000']['transitions'][0]['commands']
        self.assertEqual(command['type'],'rig.track')
        args=dict(command['args']);start,end,quantum=args.pop('start'),args.pop('end'),args.pop('quantum')
        self.assertEqual(args,dict(actor='4',node='Bone41',channel='rotation',curve='accelerate',steps=16,period=2,relative_start=False,relative_end=False,rotation_order='xyz',**{'continue':True}))
        self.assertEqual(start,[0,0,0]);self.assertAlmostEqual(quantum,math.tau/4096)
        # Pose rotations negate X and Z (RigAssetImporter.rotation).
        self.assertAlmostEqual(end[0],-64*math.tau/4096);self.assertEqual(end[1:],[0,0])
        self.assertEqual(nodes['pc.0000']['transitions'][0]['to'],'pc.0014')

    def test_bone_transform_track_channels_curves_and_descendants(self):
        # Translation, kind 1, relative start and end, repeated on the child bone (flags 0xe1).
        commands=self.bone_track('1d 01 e1 01 00 00 40 00 80 00 c0 00 00 01 00 02 00 03 05 00 02 00').compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands']
        self.assertEqual([command['args']['node'] for command in commands],['Bone0','Bone1'])
        for command in commands:
            args=command['args']
            self.assertEqual((args['channel'],args['curve'],args['steps'],args['relative_start'],args['relative_end'],args['continue'],args['quantum']),('position','approach',5,True,True,False,1/64))
            self.assertEqual((args['start'],args['end']),([1,-2,3],[4,-8,12]))
        linear,=self.bone_track('1d 02 00 00 01 00 00 00 00 00 00 00 00 fc 00 00 00 00 14 00 02 00').compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands']
        self.assertEqual((linear['args']['node'],linear['args']['curve'],linear['args']['steps']),('Bone1','linear',20))
        self.assertAlmostEqual(linear['args']['end'][0],math.tau/4)

    def test_bone_transform_track_rejects_what_has_no_established_owner(self):
        for code,message in (
            ('1d 00 00 02 00 01 00 00 00 00 00 00 40 00 00 00 00 00 10 00 02 00','on the Gear root at 0x0000'),
            ('1d 01 02 00 00 00 00 10 00 10 00 10 00 02 00 02 00 02 08 00 02 00','bone scale track'),
            ('1d 01 00 03 00 00 00 00 00 00 00 00 00 00 00 00 00 00 08 00 02 00','track kind 3'),
            ('1d 01 00 02 ff 01 00 00 c0 00 00 00 00 00 00 00 00 00 01 00 02 00','persistent bone transform track'),
            ('1d 01 08 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 08 00 02 00','track flags 0x08'),
            ('1d 01 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 00 02 00','invalid bone transform track'),
            ('1d 03 00 02 00 01 00 00 00 00 00 00 40 00 00 00 00 00 10 00 02 00','absent bone'),
            ('1d 01 20 02 00 01 00 00 00 00 00 00 40 00 00 00 00 00 10 00 02 00','unverified accelerating bone transform track'),
            ('1d 01 01 02 00 01 00 00 00 00 00 00 00 0e 00 00 00 00 10 00 02 00','unverified accelerating bone transform track'),
            # OP0A frees one bone's tracks; the stop it lowers to would also end the scripted track.
            ('1d 01 00 02 00 01 00 00 00 00 00 00 40 00 00 00 00 00 10 00 0a 00 02 00','single-bone track release'),
            # OP21 of the track's group would wait for the scripted track as well.
            ('1d 01 00 00 00 00 00 00 00 00 00 00 40 00 00 00 00 00 10 00 21 00 02 00','animation wait on a bone transform track')):
            with self.assertRaisesRegex(ValueError,message):self.bone_track(code).compile()
        with self.assertRaisesRegex(ValueError,'Truncated Gear bone transform track'):
            self.compiler(bytes.fromhex('1d 2a 00 02 00 01 00 00')).compile()
        with self.assertRaisesRegex(ValueError,'requires its battle geometry'):
            self.compiler(bytes.fromhex('1d 01 00 02 00 01 00 00 00 00 00 00 40 00 00 00 00 00 10 00 02 00')).compile()

    def test_action_past_the_rig_table_is_rejected_by_name(self):
        # Sword Seraph: poses + 48 actions, and a decision routine that asks for action 48.
        rig=SimpleNamespace(data2=[[b'poses']+[bytes.fromhex('0200')]*48,b''],parts=lambda value:value,auxiliary_data={})
        self.assertEqual(GearEventCompiler(rig,47,'3').code,bytes.fromhex('0200'))
        with self.assertRaisesRegex(ValueError,'Gear action 48 lies past the 48 actions of its rig'):
            GearEventCompiler(rig,48,'3')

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

    def test_world_ribbon_active_and_stop_records_have_different_source_lengths(self):
        active=struct.pack('<h6B6B6h2B',0,4,2,1,1,1,8,64,32,223,0,0,0,-64,128,192,64,-128,-192,1,0)
        stopped=struct.pack('<h4B',3,4,2,0,0)
        records,end=GearEventCompiler.timed_events(active+stopped,0,2)
        self.assertEqual(end,34)
        self.assertEqual(records[0]['start'],[-64,128,192])
        self.assertEqual(records[0]['initial_color'],[64,32,223])
        self.assertFalse(records[1]['enabled'])
        rig=SimpleNamespace(data1=[b'',b'',bytes(8)],ANIMATION_RATE=30)
        program=GearEventCompiler.timeline_program(rig,records,10,'4',sound_variant=0,identifier='ribbon.test')
        start=program['catalog'][0]['nodes']['record.0']['transitions'][0]['commands'][0]
        stop=program['catalog'][0]['nodes']['record.1.emit']['transitions'][0]['commands'][0]
        self.assertEqual(start['type'],'rig.ribbon')
        self.assertEqual(start['args']['start'],[-1,-2,3])
        self.assertEqual(start['args']['end'],[1,2,-3])
        self.assertEqual((start['args']['slot'],start['args']['anchor'],start['args']['period'],start['args']['fade_period'],start['args']['color_fraction_bits']),(2,'Bone0',1,2,6))
        self.assertEqual(stop,dict(type='rig.ribbon',args=dict(actor='4',slot=2,enabled=False)))
        for cut in (active[:5],active[:-1]):
            with self.assertRaises(ValueError):GearEventCompiler.timed_events(cut,0,1)

    def test_screen_ribbon_record_shares_the_world_layout_and_keeps_screen_points(self):
        # Types 3 and 4 share 800ae824; type 3 samples projected points (800a0368) drawn in front (800a2fd8).
        active=struct.pack('<h6B6B6h2B',0,3,1,1,1,1,8,64,32,223,0,0,0,-64,128,192,64,-128,-192,1,0)
        stopped=struct.pack('<h4B',3,3,1,0,0)
        records,end=GearEventCompiler.timed_events(active+stopped,0,2)
        self.assertEqual(end,34)
        rig=SimpleNamespace(data1=[b'',b'',bytes(8)],ANIMATION_RATE=30)
        program=GearEventCompiler.timeline_program(rig,records,10,'4',sound_variant=0,identifier='ribbon.screen')
        start=program['catalog'][0]['nodes']['record.0']['transitions'][0]['commands'][0]
        stop=program['catalog'][0]['nodes']['record.1.emit']['transitions'][0]['commands'][0]
        self.assertTrue(start['args']['screen_space']);self.assertEqual(start['args']['start'],[-1,-2,3])
        self.assertEqual(stop,dict(type='rig.ribbon',args=dict(actor='4',slot=1,enabled=False)))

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

    def test_recursive_visibility_follows_bones_without_hiding_other_roots(self):
        for flags,visible in ((0x80,False),(0x81,True)):
            compiler=self.compiler(bytes((0x23,flags,1,0,2,0)))
            compiler.rig.data1[2]=struct.pack('<10h',0,-1,-1,0,1,1,2,-1,3,0)
            commands=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands']
            self.assertEqual(commands,[dict(type='rig.part_visible',args=dict(actor='4',part='Part'+str(part),visible=visible)) for part in (0,2,4)])

    def test_detached_part_copies_the_live_pose_and_returns_its_bones(self):
        # 800ab898 detaches bone 1's subtree into a copy running action 40;
        # 800abb48 returns the copy's bones and runs the source's action 39.
        links=struct.pack('<10h',0,-1,-1,0,1,1,2,-1,3,0)
        declared=[]
        compiler=self.compiler(bytes.fromhex('15 28 01 00 00 00'));compiler.rig.data1[2]=links;compiler.target='0'
        compiler.context=dict(actors={'4':dict(rig='r',position=dict(x=0,y=0,z=0))},declare_clone=lambda actor,bone:declared.append((actor,bone)) or '501')
        commands=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands']
        self.assertEqual(declared,[('4',1)])
        self.assertEqual(commands[0],dict(type='rig.copy_pose',args=dict(actor='501',source='4')))
        shown={command['args']['part']:command['args']['visible'] for command in commands if command['type']=='rig.part_visible' and command['args']['actor']=='501'}
        self.assertEqual(shown,dict(Part0=True,Part2=True,Part3=False,Part4=True))
        self.assertIn(dict(type='actor.rig_visible',args=dict(actor='501',visible=True)),commands)
        self.assertEqual([command['args']['part'] for command in commands if command['type']=='rig.part_visible' and command['args']['actor']=='4'],['Part0','Part2','Part4'])
        self.assertEqual(commands[-1],dict(type='compiler.gear_request',args=dict(actor='501',origin='4',target='0',attack_target='0',action=40)))
        clone=self.compiler(bytes.fromhex('5f 00 01 00 16 27'));clone.rig.data1[2]=links;clone.actor='501';clone.target='0'
        clone.context=dict(actors={'4':dict(rig='r',position=dict(x=0,y=0,z=0)),'501':dict(rig='r',position=dict(x=0,y=0,z=0),clone_of=('4',1))})
        nodes=clone.compile()['catalog'][-1]['nodes']
        commands=nodes['pc.0004']['transitions'][0]['commands']
        self.assertEqual([command['args']['part'] for command in commands if command['type']=='rig.part_visible'],['Part0','Part2','Part4'])
        self.assertTrue(all(command['args']['actor']=='4' and command['args']['visible'] for command in commands if command['type']=='rig.part_visible'))
        self.assertIn(dict(type='actor.rig_visible',args=dict(actor='501',visible=False)),commands)
        self.assertEqual(commands[-1]['args'],dict(actor='4',origin='501',target='0',attack_target='0',action=39,tail=True))
        with self.assertRaisesRegex(ValueError,'rule flags'):
            stray=self.compiler(bytes.fromhex('5f 00 01 00 00 00'));stray.context=dict(actors={'4':dict(rig='r',position=dict(x=0,y=0,z=0))});stray.compile()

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

    def test_sprite_target_needs_no_mecha_busy_owner(self):
        compiler=self.compiler(bytes.fromhex('6eff 0100 0200'))
        compiler.target='5';compiler.context=dict(actors={'5':dict(rig=None,position=dict(x=0,y=0,z=0))})
        edge=compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]
        self.assertNotIn('when',edge)
        self.assertNotIn('5',compiler.compile()['world']['rig_resources'])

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
        branches=GearEventCompiler.pose_program(rig,0,0,loop=True,sound_variant=0)['catalog'][0]['nodes']['record.1.emit']['transitions']
        self.assertEqual(branches[0]['when'],{'all':[dict(path=['pose','hit_type'],op='gte',value=0),dict(path=['pose','hit_type'],op='lt',value=6),{'not':dict(path=['pose','hit_type'],op='in',value=[2,3,4])}]})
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
        self.assertEqual(binding,dict(type='camera.bind',args=dict(component='target',actor='4',other_actor='5',height=4,ticks=24,period=2,group=0,mode='approach')))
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
        callback=main['interrupts'][0]
        self.assertEqual(callback['to'],'pc.000a')
        self.assertEqual(callback['effects'],[dict(op='copy',path=['rig_resources','4','callbacks','timer','consumed'],value_path=['rig_resources','4','callbacks','timer','ready'])])
        self.assertEqual(observer['end_when'][0]['reason'],'cancelled')
        self.assertNotIn('cancelled',program['world']['callback_instances'][observer['id']])
        self.assertNotIn('cancelled_wait',program['world']['rig_resources']['4'])
        self.assertTrue(all(not edge.get('cancel_wait') for node in main['nodes'].values() for edge in node['transitions']))


class GearSoundFadeTests(unittest.TestCase):
    def test_fade_argument_past_the_set_selectors_fades_resident_handle_sound_plus_three(self):
        # Traffic Jam (set 26) action 32 ends with 3c 22 00 78: 800ae220 returns the constant 3 for argument 0x22.
        compiler=GearEventsTests.compiler(None,bytes.fromhex('3c 22 00 78 02 00'))
        program=compiler.compile()
        command=program['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command,dict(type='sound.volume',args=dict(asset='resident.3',volume=0,ticks=120)))
        self.assertIn(['sound',3,'sound/resident.3'],[list(request) for request in program['audio_requests']])
        with self.assertRaisesRegex(ValueError,'sound fade bank'):GearEventsTests.compiler(None,bytes.fromhex('3c 03 00 78 02 00')).compile()


class GearInlineStreamTests(unittest.TestCase):
    def test_inline_stream_reads_only_its_counted_records_and_skips_to_the_destination(self):
        # 491:5 action 32 is 63 01 14 00 followed by two records before the destination; the count is 1 (800ad6dc).
        code=bytes.fromhex('63 01 10 00 00 00 07 00 01 01 1c 00 07 00 01 00 02 00')
        compiler=GearEventsTests.compiler(None,code);compiler.context=dict(actors={'4':dict(position=dict(x=0,y=0,z=0))})
        program=compiler.compile()
        timeline=program['timelines']['gear.4.action.85.inline.0']
        self.assertIn('pc.0010',program['catalog'][-1]['nodes'])
        self.assertNotIn('pc.000a',program['catalog'][-1]['nodes'])
        self.assertEqual(sum(1 for flow in timeline['catalog'] for node in flow['nodes'] if node.startswith('record.') and not node.endswith('.emit')),1)
        with self.assertRaisesRegex(ValueError,'timed-stream boundary'):
            GearEventsTests.compiler(None,bytes.fromhex('63 02 0a 00 00 00 07 00 01 01 1c 00 07 00 01 00 02 00')).compile()


class GearCameraAnchorTests(unittest.TestCase):
    def test_point_index_byte_is_ignored_for_actor_selectors(self):
        # 495:1 action 32: 66 01 00 f9 08 0c 00 08; 800ad724 reads the byte after the selector only for f4/f5.
        geometry={key:dict(position=dict(x=0,y=0,z=0),height=2.0,radius=1.0) for key in ('4','0')}
        commands=[]
        for flags in (0,8):
            compiler=GearEventsTests.compiler(None,bytes.fromhex(f'66 01 00 f9 {flags:02x} 0c 00 08 02 00'));compiler.target='0';compiler.context=dict(actors=geometry)
            commands.append(compiler.compile()['catalog'][-1]['nodes']['pc.0000']['transitions'][0]['commands'])
        self.assertEqual(commands[0],commands[1])
        self.assertEqual(commands[0][0]['args']['other_actor'],'0')
        compiler=GearEventsTests.compiler(None,bytes.fromhex('66 01 00 f4 08 0c 00 08 02 00'));compiler.target='0';compiler.context=dict(actors=geometry)
        with self.assertRaisesRegex(ValueError,'camera anchor mode'):compiler.compile()
