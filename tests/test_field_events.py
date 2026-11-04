"""Compiler contracts use synthetic source instructions; retail integration is local."""
import struct
import math
import unittest
from asset_pipeline.field_events import FieldEventCompiler


def bundle(code):
    result = bytearray(0xc4)
    struct.pack_into('<I', result, 0x80, 1)
    return bytes(result) + code


class FieldEventsTests(unittest.TestCase):
    def test_title_menu_wait_does_not_depend_on_field_menu_flag(self):
        title = FieldEventCompiler(bundle(bytes.fromhex('fe57 fe87 00')), field=490).compile()
        nodes = title['catalog'][1]['nodes']
        self.assertEqual(nodes['pc.0002']['transitions'][0]['to'], 'pc.0004')
        self.assertNotIn('pc.0002.joining', nodes)
        self.assertNotIn('menu_open', title['world'])
        field = FieldEventCompiler(bundle(bytes.fromhex('fe55 fe87 00')), field=15).compile()
        nodes = field['flow']['nodes']
        self.assertEqual(nodes['pc.0002.joining']['transitions'][0]['when'], dict(path=['menu_open'], value=False))

    def test_battle_return_waits_keep_distinct_branch_continuations(self):
        compiled=FieldEventCompiler(bundle(bytes.fromhex('710280 fe7f 3500044d0040 00')),field=2).compile()
        nodes=compiled['flow']['nodes'];handoff=nodes['pc.0000']['transitions'][0]
        self.assertEqual(handoff['commands'],[dict(type='battle.play',args=dict(resume=True,asset=2),**{'await':True})])
        receipt=nodes[handoff['to']]['transitions'][0]
        self.assertEqual(receipt['effects'],[dict(op='set',path=['battle_transition','pending'],value=False)])
        branches=nodes['pc.0003']['transitions']
        self.assertNotEqual(branches[0]['to'],branches[1]['to'])
        self.assertEqual([nodes[edge['to']]['transitions'][0]['to'] for edge in branches],['pc.0005','pc.0003'])

    def test_field_tick_publishes_source_player_coordinates_before_scripts(self):
        from unittest.mock import patch
        from asset_pipeline.field_events import compile_disc_field
        script=bytearray(0x10c);struct.pack_into('<I',script,0x80,2)
        struct.pack_into('<2H',script,0xc4,1,5)
        script[0x104:]=bytes.fromhex('00 93008000 2c1c00')
        # Source bitmap makes Z unsigned while X/Y remain signed.
        script[0x20//16]|=1<<((0x20//2)%8)
        raw=bytearray(0x200);struct.pack_into('<3I',raw,0x144,0x200,0,0)
        struct.pack_into('<I',raw,0x14c,0x30c);struct.pack_into('<I',raw,0x150,0x30c)
        raw.extend(script)
        class Disc:
            def initial_campaign_state(self):return dict(party=[0],party_frame_mask=65535,available_party=[0],character_stats={},assigned_gears={},gold=0,inventory={},inventory_slots={})
            def field(self,number):return bytes(raw)
        with patch('asset_pipeline.field_events.unpack',side_effect=lambda data:data),patch('asset_pipeline.text.messages',return_value=[]):
            program=compile_disc_field(Disc(),15,initial_progress=15,party=[0],reachable_only=True)
        effects=program['actions']['field.tick']['effects']
        self.assertEqual(effects[-4:-1],[dict(op='copy',path=['vars',str(offset)],scope='facts',value_path=['positions','1',axis],scale=scale,rounding='floor',bits=16,signed=signed) for offset,axis,scale,signed in ((30,'x',64,True),(32,'z',64,False),(34,'y',-64,True))])
        self.assertTrue(all(str(offset) in program['world']['vars'] for offset in (30,32,34)))
        self.assertFalse(program['world']['first_tick'])
        self.assertEqual(effects[-1],dict(op='set',path=['first_tick'],value=True))
        self.assertTrue(all(dict(path=['first_tick'],value=True) in flow['when']['all'] for flow in program['catalog'] if '.script.' in flow['id'] and not flow['id'].endswith('.script.0')))
        commands=[command for flow in program['catalog'] if flow['id']=='field.15.actor.1.script.1' for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertEqual(commands,[dict(type='rig.animation',args=dict(actor='1',animation=12),**{'await':False})])
        checkpoint=next(flow for flow in program['catalog'] if flow['id']=='field.checkpoint')
        self.assertEqual(checkpoint['when'],{'all':[dict(path=['checkpoint','pending'],value=True),dict(path=['initialized_count'],value=2)]})
        self.assertFalse(program['world']['checkpoint']['pending'])
        restored=checkpoint['nodes']['restore']['transitions'][0]['effects']
        self.assertEqual(restored[1:4],[{key:value for key,value in dict(op,value_path=['checkpoint','position',axis]).items() if key!='scope'} for op,axis in zip(effects[-4:-1],('x','z','y'))])
        self.assertTrue(all(dict(path=['checkpoint','pending'],value=False) in flow['when']['all'] for flow in program['catalog'] if '.script.' in flow['id'] and not flow['id'].endswith('.script.0')))

    def test_camera_actor_snapshot_sets_only_the_desired_target(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('62fb00')),field=9).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='copy',path=['presentation','camera','target','end'],value_path=['entities','0','position'])])
        self.assertEqual(edge['commands'],[dict(type='camera.point',args=dict(component='target',role='end'),args_from=dict(position=['presentation','camera','target','end']))])

    def test_gold_comparison_retains_the_full_unsigned_amount(self):
        code=bytes.fromhex('8effffffff0b00 87098000 87088000')
        flow=FieldEventCompiler(bundle(code),field=5).compile()['flow']
        edges=flow['nodes']['pc.0000']['transitions']
        self.assertEqual(edges[0]['when'],dict(path=['gold'],op='gte',value=4294967295))
        self.assertEqual(edges[1]['to'],'pc.000b')

    def test_walkmesh_flags_separate_disabled_and_unrestricted_layers(self):
        for value,disabled,unrestricted in ((0,[],[]),(1,[0],[]),(0x10,[],[0]),(0x24,[2],[1]),(0x77,[0,1,2],[0,1,2]),(0x88,[],[])):
            command=FieldEventCompiler(bundle(bytes([0x1f,value,0])),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
            self.assertEqual(command,dict(type='actor.collision_layers',args=dict(actor='0',disabled_layers=disabled,unrestricted_layers=unrestricted),**{'await':False}))

    def test_empty_dialogue_bank_does_not_expand_the_minus_one_sentinel(self):
        from asset_pipeline.text import messages
        self.assertEqual(messages(bytes.fromhex('ffff000000000000')),[])
        self.assertEqual(messages(bytes.fromhex('ffff000000ffff000000')),[])

    def test_actor_suppression_keeps_sprite_lighting_out_of_the_command(self):
        command=FieldEventCompiler(bundle(bytes.fromhex('fe09 0180 00')),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['type'],'actor.mecha_suppression')
        self.assertEqual(command['args'],dict(actor='0',suppressed=True))

    def test_flag_400_is_not_assumed_to_toggle_a_shadow(self):
        for enabled in (0,1):
            edge=FieldEventCompiler(bundle(bytes([0xfe,7,enabled,0])),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertFalse(edge.get('commands'))
            flag=next(value for value in edge['effects'] if value['path'][-1]=='flags4')
            self.assertEqual(flag['value'],0x400 if enabled else -0x401)

    def test_worldmap_handoff_resolves_operand_flags_and_preserves_full_yaw(self):
        for flags in (0xf0,0x90):
            command=FieldEventCompiler(bundle(bytes.fromhex('56 0004 0200')+bytes.fromhex('ffff' if flags==0xf0 else 'fe00')+bytes.fromhex('0100')+bytes([flags])),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
            self.assertEqual(command['type'],'worldmap.enter');self.assertTrue(command['await'])
            self.assertEqual(command['args']['return_field'],1024)
            if flags==0xf0:self.assertEqual(command['args'],dict(return_field=1024,position=2,yaw=65535,mode=1))
            else:self.assertEqual(command['args_from'],dict(position=['vars','2'],yaw=['vars','254']))

    def test_party_formation_preserves_source_coordinates_and_end_angles(self):
        code=bytes.fromhex('fe23 c0ff 8000 0001 00ff 4000 c0fe fc fd80 ff80 0280 00')
        edge=FieldEventCompiler(bundle(code),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        values={tuple(e['path']):e['value'] for e in edge['effects']}
        self.assertEqual(values[('presentation','party_destinations','0','x')],-1)
        self.assertEqual(values[('presentation','party_destinations','2','z')],-5)
        self.assertEqual(values[('presentation','party_destinations','1','angle')],255)
        self.assertTrue(edge['commands'][0]['await'])
        self.assertEqual(edge['commands'][0]['type'],'party.formation')

    def test_three_dimensional_move_does_not_snap_back_to_walkmesh(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('4c c0ff 8000 4000 e0 00')),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual([e['value'] for e in edge['effects']],[-1,2,-1])
        self.assertFalse(edge['commands'][0]['args']['follow_surface'])
        self.assertNotIn('max_ticks',edge['commands'][0]['args'])

    def test_music_tempo_uses_driver_256_scale_and_240_hz_ramp(self):
        command=FieldEventCompiler(bundle(bytes.fromhex('fe10 7080 b084 00')),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(scale=112/256,ticks=150))

    def test_signed_movie_range_retains_sector_and_absolute_frame_numbers(self):
        command=FieldEventCompiler(bundle(bytes.fromhex('fea0 0600 4826 d503 4704 0800 f8 00')),field=20).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args']['first_frame'],981)
        self.assertEqual(command['args']['frames'],1095)
        self.assertEqual(command['args']['sector_offset'],9800)
        self.assertFalse(command['args']['skippable'])

    def test_temporary_upload_release_and_debug_print_preserve_the_visible_actor(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe16 fe743e00 00')),field=16).compile()['flow']
        for key,target in (('pc.0000','pc.0002'),('pc.0002','pc.0006')):
            edge=flow['nodes'][key]['transitions'][0]
            self.assertEqual(edge.get('commands',[]),[])
            self.assertEqual(edge.get('effects',[]),[])
            self.assertEqual(edge['to'],target)
        with self.assertRaises(ValueError):FieldEventCompiler(bundle(bytes.fromhex('fe743e')),field=16).compile()

    def test_dialog_activation_commands_disable_and_restore_manual_interaction(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('2a2b00')),field=17).compile()['flow']
        for key,enabled in (('pc.0000',False),('pc.0001',True)):
            self.assertEqual(flow['nodes'][key]['transitions'][0]['commands'][0]['args'],dict(actor='0',enabled=enabled))

    def test_party_damage_selects_the_live_slot_and_clamps_before_u16_storage(self):
        compiled=FieldEventCompiler(bundle(bytes.fromhex('7b07008100')),field=17,party=[0]).compile()
        nodes=compiled['flow']['nodes']
        edge=nodes['pc.0000.hp.2']['transitions'][0]
        self.assertEqual(edge['when'],dict(path=['party','0'],value=2))
        self.assertEqual(edge['effects'],[dict(op='math',path=['character_stats','2','hp'],operator='sub',bits=32,signed=True,value=7)])
        clamp=nodes['pc.0000.hp.2.clamp']['transitions']
        self.assertEqual(clamp[0]['effects'][0]['value'],1)
        self.assertEqual(clamp[1]['effects'][0],dict(op='bit_and',path=['character_stats','2','hp'],value=65535))
        variable=FieldEventCompiler(bundle(bytes.fromhex('7b06040000')),field=17,party=[0]).compile()['flow']['nodes']['pc.0000.hp.0']['transitions'][0]
        self.assertEqual(variable['when'],dict(path=['party'],op='contains',value=0))
        self.assertEqual(variable['effects'][0]['value_path'],['vars','1030'])

    def test_recovery_updates_inactive_characters_as_well_as_party_members(self):
        nodes=FieldEventCompiler(bundle(bytes.fromhex('797a00')),field=17).compile()['flow']['nodes']
        for key,resource in (('pc.0000','hp'),('pc.0001','ep')):
            copies=[effect for effect in nodes[key]['transitions'][0]['effects'] if effect['op']=='copy']
            self.assertEqual(len(copies),11)
            self.assertEqual(copies[-1],dict(op='copy',path=['character_stats','10',resource],value_path=['character_stats','10','max_'+resource]))

    def test_item_quantity_resolves_the_current_selected_item_and_defaults_to_zero(self):
        nodes=FieldEventCompiler(bundle(bytes.fromhex('34 1005 1405 00')),field=17).compile()['flow']['nodes']
        effect=nodes['pc.0000']['transitions'][0]['effects'][0]
        self.assertEqual(effect,dict(op='copy',path=['vars','1300'],value_path=['inventory'],index_path=['vars','1296'],default=0,rounding='floor',bits=16,signed=True))
        immediate=FieldEventCompiler(bundle(bytes.fromhex('34 5880 1405 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]['effects']
        self.assertEqual(immediate[0],dict(op='set',path=['entities','0','item_query'],value=88))
        self.assertEqual(immediate[1]['index_path'],immediate[0]['path'])

    def test_item_removal_never_decrements_an_absent_stack(self):
        last,edge,absent=FieldEventCompiler(bundle(bytes.fromhex('8d 5880 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual(last['when'],dict(path=['inventory','88'],value=1))
        self.assertEqual(edge['when'],dict(path=['inventory','88'],op='gt',value=1))
        self.assertEqual(edge['effects'],[dict(op='add',path=['inventory','88'],value=-1)])
        self.assertNotIn('effects',absent)
        self.assertEqual(absent['to'],'pc.0003')

    def test_variable_facing_is_read_from_live_event_state(self):
        command=FieldEventCompiler(bundle(bytes.fromhex('69 0e05 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command,dict(type='actor.face',args=dict(actor='0'),args_from=dict(angle=['vars','1294']),**{'await':False}))

    def test_active_sound_pan_does_not_restart_or_change_volume(self):
        command=FieldEventCompiler(bundle(bytes.fromhex('fe63 7f80 0380 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command,dict(type='sound.pan',args=dict(channel=3,pan=63/64),**{'await':False}))

    def test_flight_keeps_signed_xyz_and_its_source_deadline(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('4d 7efd c405 e0 30fd 1e80 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        position={effect['path'][-1]:effect['value'] for effect in edge['effects']}
        self.assertEqual(position,dict(x=-642/64,z=1476/64,y=720/64))
        self.assertEqual(edge['commands'][0],dict(type='actor.move',args=dict(actor='0',follow_surface=False,max_ticks=30),args_from=dict(destination=['entities','0','destination']),**{'await':True}))
        dynamic=FieldEventCompiler(bundle(bytes.fromhex('4d 0004 0204 00 0404 1e80 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]['effects']
        self.assertEqual([effect['scale'] for effect in dynamic],[1/64,1/64,-1/64])
        self.assertEqual([effect['value_path'] for effect in dynamic],[['vars','1024'],['vars','1026'],['vars','1028']])

    def test_two_actor_facing_preserves_the_requested_actor_and_target(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe17 01 02 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0],dict(type='actor.face_actor',args=dict(actor='1',target='2'),**{'await':False}))
        self.assertEqual(edge['to'],'pc.0004')

    def test_current_actor_id_is_not_decoded_as_a_character_selector(self):
        script=bytearray(0x84+256*64);struct.pack_into('<I',script,0x80,256)
        script.extend(bytes.fromhex('6f fb 00'))
        command=FieldEventCompiler(bytes(script),field=17,actor=255).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(actor='255',target='255'))

    def test_no_push_flag_preserves_walkmesh_for_roaming_npcs(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('20 0d 80 00')),field=1).compile()['flow']
        args=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args']
        self.assertFalse(args['pushable'])
        self.assertFalse(args['collision'])
        self.assertNotIn('walkmesh',args)

    def test_interaction_point_uses_the_original_model_right_axis(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('46 00')),field=1).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(actor='0',distance=0.5625,direction=[1,0,0]))

    def test_variable_character_selection_is_bound_at_execution(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('16 3e 00 00')),field=14,party=[0]).compile()['flow']
        present,absent=flow['nodes']['pc.0000']['transitions']
        self.assertEqual(present['when'],dict(path=['party'],op='contains',value_path=['vars','62']))
        self.assertEqual(present['commands'][0],dict(type='actor.character',args=dict(actor='0'),args_from=dict(asset=['vars','62'])))
        self.assertEqual(absent['end'],'absent_party')
        self.assertIn('pc.0003',flow['nodes'])

    def test_variable_sprites_and_portraits_do_not_bake_in_the_initial_variable(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('0b 06 04 fe 0d 3e 00 00')),field=14).compile()['flow']
        sprite=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        portrait=flow['nodes']['pc.0003']['transitions'][0]['commands'][0]
        self.assertEqual(sprite['args_from'],dict(asset=['vars','1030']))
        self.assertNotIn('asset',sprite['args'])
        self.assertEqual(portrait['args_from'],dict(character=['vars','62']))

    def test_model_swivel_uses_signed_source_axis_and_absolute_visual_command(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('d9 08 04 d7 00 84 00')),field=14).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'][0],dict(op='copy',path=['entities','0','model_rotation'],value_path=['vars','1032'],scale=-math.tau/4096))
        self.assertEqual(edge['commands'][0]['type'],'actor.model_rotation')
        self.assertEqual(edge['commands'][0]['args_from'],dict(radians=['entities','0','model_rotation']))
        command=flow['nodes']['pc.0003']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(actor='0',axis='x',radians=-math.pi/2))

    def test_world_rotation_uses_the_source_compass_without_a_quarter_turn(self):
        for heading in range(8):
            flow=FieldEventCompiler(bundle(bytes([0x69,heading,0x80,0])),field=14).compile()['flow']
            self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(actor='0',angle=heading))

    def test_rectangular_actor_bounds_do_not_disable_well_events(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('f8 00 00 20 18 3c 3c 04 00 00')),field=1).compile()['flow']
        command=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command,dict(type='actor.bounds',args=dict(actor='0',shape='box'),**{'await':False}))
        command=flow['nodes']['pc.0004']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(actor='0',width=1.875,depth=1.875,height=0.125))

    def test_camera_capture_publishes_live_coordinates_to_later_event_math(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('ab 00')),field=14).compile()['flow']
        command=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertTrue(command['await'])
        writes=flow['nodes']['pc.0000.waiting']['transitions'][0]['effects']
        self.assertEqual(writes,[dict(op='copy',path=['presentation','camera',component,'start'],scope='facts',value_path=[component]) for component in ('target','eye')])
    def test_camera_orbit_uses_the_same_eye_target_basis_as_geometry(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('b5 01 80 0a 80 00')),field=14).compile()['flow']
        command=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(sector=5,ticks=10))

    def test_2d_placement_resets_height_using_the_active_walkmesh(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('19 40 00 80 ff c0 00')),field=2).compile()['flow']
        commands=flow['nodes']['pc.0000']['transitions'][0]['commands']
        self.assertEqual([command['type'] for command in commands],['actor.position','actor.ground'])
        self.assertEqual(commands[1]['args'],dict(actor='0'))

    def test_new_game_uses_the_resident_menu_handoff_before_title_resume(self):
        program = FieldEventCompiler(bundle(bytes.fromhex('fe 57 00'))).compile()
        waiting = program['catalog'][1]['nodes']['pc.0000.waiting']['transitions']
        self.assertEqual(waiting[0]['end'],'new_game')
        self.assertEqual(waiting[0]['when']['all'][1],dict(scope='facts',path=['menu_result'],value=0))
        self.assertEqual(waiting[0]['commands'][0]['type'],'game.handoff')
        self.assertNotIn('end',waiting[1])


    def test_portrait_clear_and_party_slots_are_not_asset_identifiers(self):
        for source,expected in [('fc',dict(clear=True)),('fd',dict(character=0)),('fe',dict(clear=True))]:
            flow=FieldEventCompiler(bundle(bytes.fromhex('fe 0d '+source+' 80 00')),field=1,party=[0]).compile()['flow']
            command=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
            self.assertEqual(command['args'],dict(actor='0',**expected))

    def test_unbounded_follow_has_no_invalid_negative_tick_count(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('52 fb 00')),field=1).compile()['flow']
        command = flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(actor='0',target='0'))
        self.assertTrue(command['await'])

    def test_view_branch_reads_actor_before_the_branch_address(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('fe 02 fb 06 00 00 00')),field=1).compile()['flow']
        command = flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args']['actor'],'0')
        branches = flow['nodes']['pc.0000.waiting']['transitions']
        self.assertEqual([edge['to'] for edge in branches],['pc.0005','pc.0006'])

    def test_parked_invocation_does_not_end_or_publish_frame_timers(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('5b ff')),field=4).compile()['flow']
        edge = flow['nodes']['pc.0000']['transitions'][0]
        self.assertNotIn('end',edge)
        self.assertEqual(edge['commands'],[dict(type='actor.stop',args=dict(actor='0'))])
        self.assertEqual(flow['nodes'][edge['to']]['transitions'],[])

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
            FieldEventCompiler(bundle(b'\0'), field=22)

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
        self.assertNotIn('when', skipped)
        accepted = requested['nodes']['pc.0000']['transitions'][0]
        self.assertIn(dict(path=['entities','0','enabled'],value=True),accepted['when']['all'])
        self.assertIn(dict(path=['requests','0.4','requested'],value_path=['requests','0.4','completed']),accepted['when']['all'])
        self.assertNotIn('effects', skipped)

    def test_bit_commands_are_not_misread_as_multiplication(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('3a 00 04 03 00 40 3b 00 04 01 00 40 00')),field=4).compile()['flow']
        for pc,operator,value in [('pc.0000','set_bit',3),('pc.0006','clear_bit',1)]:
            effect = flow['nodes'][pc]['transitions'][0]['effects'][0]
            self.assertEqual((effect['operator'],effect['value'],effect['bits']),(operator,value,16))

    def test_animation_complements_select_the_special_bundle(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('fe 4d 01 5e 00')),field=14).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(actor='0',animation=1,special=True))
        self.assertTrue(flow['nodes']['pc.0003']['transitions'][0]['commands'][0]['await'])

    def test_time_scale_controls_animation_rate_instead_of_world_speed(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('21 00 82 00')),field=4).compile()['flow']
        command = flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command,dict(type='actor.time_scale',args=dict(actor='0',value=0.5),**{'await':False}))
