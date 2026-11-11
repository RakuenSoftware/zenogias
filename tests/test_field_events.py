"""Compiler contracts use synthetic source instructions; retail integration is local."""
import struct
import math
import json
import unittest
from asset_pipeline.field_events import FieldEventCompiler


def bundle(code):
    result = bytearray(0xc4)
    struct.pack_into('<I', result, 0x80, 1)
    return bytes(result) + code


class FieldEventsTests(unittest.TestCase):
    def test_visibility_resolves_party_addresses_and_self(self):
        for opcode,visible in ((0x24,True),(0x25,False)):
            for operand,slot in ((0xff,'0'),(0xfe,'1'),(0xfd,'2')):
                flow=FieldEventCompiler(bundle(bytes((opcode,operand,0))),field=69).compile()['flow']
                edges=flow['nodes']['pc.0000']['transitions']
                self.assertEqual(edges[0]['when'],dict(path=['party_actors',slot],value=0))
                self.assertEqual(edges[0]['commands'],[dict(type='actor.visible',args=dict(actor='0',visible=visible),**{'await':False})])
                self.assertEqual(edges[-1],dict(automatic=True,to='pc.0002'))
            flow=FieldEventCompiler(bundle(bytes((opcode,0xfb,0))),field=69).compile()['flow']
            self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(actor='0',visible=visible))

    def test_direction_facing_resolves_party_slot_operands(self):
        # 67 (8009abfc -> 8009a958): actor operand through 8009cdb4.
        header=bytearray(0x84+3*64);struct.pack_into('<I',header,0x80,3)
        flow=FieldEventCompiler(bytes(header)+bytes.fromhex('67fd0280 00'),field=69,actor=1).compile()['flow']
        edges=flow['nodes']['pc.0000']['transitions']
        self.assertEqual([edge.get('when') for edge in edges],[dict(path=['party_actors','2'],value=target) for target in range(3)]+[None])
        self.assertEqual(edges[1]['commands'],[dict(type='actor.face',args=dict(actor='1',angle=2,relative_camera=False),**{'await':False})])

    def test_facing_resolves_party_slot_operands(self):
        # fe 17 (8009aa00): both operands through 8009cdb4; an empty slot skips.
        header=bytearray(0x84+3*64);struct.pack_into('<I',header,0x80,3)
        flow=FieldEventCompiler(bytes(header)+bytes((0xfe,0x17,0xfe,0x02,0)),field=69,actor=1).compile()['flow']
        edges=flow['nodes']['pc.0000']['transitions']
        self.assertEqual([edge.get('when') for edge in edges],[dict(path=['party_actors','1'],value=target) for target in range(3)]+[None])
        self.assertEqual(edges[2]['commands'],[dict(type='actor.face_actor',args=dict(actor='2',target='2'),**{'await':False})])
        self.assertTrue(all(edge['to']=='pc.0004' for edge in edges))
        flow=FieldEventCompiler(bytes(header)+bytes((0xfe,0x17,0xfb,0xfd,0)),field=69,actor=1).compile()['flow']
        edges=flow['nodes']['pc.0000']['transitions']
        self.assertEqual(edges[0],dict(automatic=True,when=dict(path=['party_actors','2'],value=0),commands=[dict(type='actor.face_actor',args=dict(actor='1',target='0'),**{'await':False})],to='pc.0004'))

    def test_own_flag_tests_share_the_selected_actor_branches(self):
        # fe 30..33 (8008e3e8..8008e46c -> 8008e148): mask@2, jump@4, length 6.
        for ex,bank,shift in ((0x30,'flags0',0),(0x31,'flags0',16),(0x33,'flags4',16)):
            flow=FieldEventCompiler(bundle(bytes((0xfe,ex))+bytes.fromhex('0200 0700 00 00')),field=15).compile()['flow']
            edges=flow['nodes']['pc.0000']['transitions']
            self.assertEqual(edges[0]['when'],dict(path=['entities','0',bank],op='mask',value=2<<shift))
            self.assertEqual([edge['to'] for edge in edges],['pc.0006','pc.0007'])
        # fe 32 with flags4 0x4000 probes the standing surface like fe 36.
        nodes=FieldEventCompiler(bundle(bytes.fromhex('fe32 0040 0700 00 00')),field=15).compile()['flow']['nodes']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['commands'],[dict(type='actor.surface_probe',args=dict(actor='0',target='1'),**{'await':True})])
        branch=nodes['pc.0000.surface_flags.branch']['transitions']
        self.assertEqual(branch[0]['when'],dict(path=['entities','0','flags4'],op='mask',value=0x4000))
        self.assertEqual([edge['to'] for edge in branch],['pc.0006','pc.0007'])
        # The selected-actor form keeps its seven-byte layout.
        edges=FieldEventCompiler(bundle(bytes.fromhex('fe36 8000 fb 0800 00 00')),field=15).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual([edge['to'] for edge in edges],['pc.0007','pc.0008'])

    def test_own_colour_bank_uses_the_selected_actor_tint(self):
        # fe 5f (8008f1c8): mode@2, r/g/b@3/5/7, length 9.
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe5f 03 2880 1480 0404 00')),field=25).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['to'],'pc.0009')
        self.assertEqual(edge['commands'][0]['type'],'sprite.style')
        self.assertEqual(edge['commands'][0]['args'],dict(actor='0',red=40/128,green=20/128,second_red=40/128,second_green=20/128))
        self.assertEqual(edge['commands'][0]['args_from'],dict(blue=['entities','0','query_color','b'],second_blue=['entities','0','query_color','b']))
        self.assertEqual(edge['effects'][0],dict(op='copy',path=['entities','0','query_coordinate'],value_path=['vars','1028'],bits=8,signed=False))
        # Mode 3 also stores the same triple as the second colour (+ff..101), bound to the same operands.

    def test_colour_bank_modes_select_the_first_and_second_colour(self):
        # 8008f1c8: byte@2 bit 0 stores +fc..fe (ordinary drawing, upper clip part, layer of subgroup 4), bit 1
        # +ff..101 (lower clip part, layer of subgroup 3); field 130 actor 4 slot 4: fe 5f 02 4080 4080 4080.
        commands=lambda code:FieldEventCompiler(bundle(code),field=25).compile()['flow']['nodes']['pc.0000']['transitions'][0].get('commands',[])
        self.assertEqual(commands(bytes.fromhex('fe5f 02 4080 4080 4080 00'))[0]['args'],dict(actor='0',second_red=.5,second_green=.5,second_blue=.5))
        self.assertEqual(commands(bytes.fromhex('fe5f 01 4080 2080 1080 00'))[0]['args'],dict(actor='0',red=.5,green=.25,blue=.125))
        self.assertEqual(commands(bytes.fromhex('fe5f 03 4080 4080 4080 00'))[0]['args'],dict(actor='0',red=.5,green=.5,blue=.5,second_red=.5,second_green=.5,second_blue=.5))
        self.assertEqual(commands(bytes.fromhex('fe5f 00 4080 4080 4080 00')),[])
        # Field 125 actor 36: fe 5f 02 7c04 7e04 8004, the second colour from variables 0x47c/0x47e/0x480.
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe5f 02 7c04 7e04 8004 00')),field=25).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0]['args'],dict(actor='0'))
        self.assertEqual(edge['commands'][0]['args_from'],{'second_'+channel:['entities','0','query_color',channel[0]] for channel in ('red','green','blue')})
        self.assertEqual(edge['effects'][0],dict(op='copy',path=['entities','0','query_coordinate'],value_path=['vars','1148'],bits=8,signed=False))
        with self.assertRaisesRegex(ValueError,'Unknown actor colour bank selector'):
            FieldEventCompiler(bundle(bytes.fromhex('fe5f 04 4080 4080 4080 00')),field=25).compile()

    def test_flag_02000800_hides_the_sprite_and_suppresses_the_gear(self):
        hidden=lambda actor:[dict(type='actor.mecha_suppression',args=dict(actor=actor,suppressed=True),**{'await':False}),dict(type='actor.visible',args=dict(actor=actor,visible=False),**{'await':False})]
        flag=[dict(op='math',path=['entities','0','flags4'],operator='bit_or',value=0x02000800,bits=32,signed=False)]
        for code,following in (('fec3 00','pc.0002'),('fec4 fb 00','pc.0003'),('fec4 00 00','pc.0003')):
            edge=FieldEventCompiler(bundle(bytes.fromhex(code)),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual((edge['to'],edge['effects'],edge['commands']),(following,flag,hidden('0')))
        # 8009cdb4: ff/fe/fd select the party slots' actors; an empty slot is skipped.
        for operand,slot in ((0xff,'0'),(0xfe,'1'),(0xfd,'2')):
            edges=FieldEventCompiler(bundle(bytes((0xfe,0xc4,operand,0))),field=15).compile()['flow']['nodes']['pc.0000']['transitions']
            self.assertEqual(edges[0]['when'],dict(path=['party_actors',slot],value=0))
            self.assertEqual((edges[0]['effects'],edges[0]['commands']),(flag,hidden('0')))
            self.assertEqual(edges[-1],dict(automatic=True,to='pc.0003'))
        with self.assertRaisesRegex(ValueError,'Unresolved hidden actor'):
            FieldEventCompiler(bundle(bytes.fromhex('fec4 05 00')),field=15).compile()

    def test_surface_flags_select_standing_and_turning(self):
        # f8 mode 2/6 sets/clears low flags4 bits; 0x80 is the standable model
        # surface (80084158) and 0x40 arms the 800828d0 turn of its rider.
        for mode,mask,args in ((2,0x80,dict(enabled=True)),(6,0x80,dict(enabled=False)),(2,0xc0,dict(enabled=True,carry=True)),
                               (6,0xc0,dict(enabled=False,carry=False)),(2,0x40,dict(carry=True)),(6,0x40,dict(carry=False))):
            edge=FieldEventCompiler(bundle(bytes((0xf8,mode,mask,0,0))),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['to'],'pc.0004')
            self.assertEqual(edge['effects'],[dict(op='math',path=['entities','0','flags4'],operator='bit_and' if mode&4 else 'bit_or',value=~mask if mode&4 else mask,bits=32,signed=False)])
            self.assertEqual(edge['commands'],[dict(type='actor.collision_surface',args=dict(actor='0',**args),**{'await':False})])
        with self.assertRaisesRegex(ValueError,'Untranslated field flag behavior flags4/0xc1'):
            FieldEventCompiler(bundle(bytes.fromhex('f802 c100 00')),field=15).compile()

    def test_gear_release_stops_drawing_the_model(self):
        # fe ca (800a0ee8): both phases clear flags4 0x2000; length 3.
        for phase in (0,1):
            edge=FieldEventCompiler(bundle(bytes((0xfe,0xca,phase,0))),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['to'],'pc.0003')
            self.assertEqual(edge['effects'],[dict(op='math',path=['entities','0','flags4'],operator='bit_and',value=-0x2001,bits=32,signed=False)])
            self.assertEqual(edge['commands'],[dict(type='actor.rig_visible',args=dict(actor='0',visible=False),**{'await':False})])
        with self.assertRaisesRegex(ValueError,'gear release phase'):
            FieldEventCompiler(bundle(bytes.fromhex('feca 02 00')),field=15).compile()

    def test_single_character_recovery_refills_hp_and_ep(self):
        # fe db (80097200): record index@2, length 4.
        edge=FieldEventCompiler(bundle(bytes.fromhex('fedb 0980 00')),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['to'],'pc.0004')
        self.assertEqual(edge['effects'],[dict(op='copy',path=['character_stats','9',resource],value_path=['character_stats','9','max_'+resource]) for resource in ('hp','ep')])
        with self.assertRaisesRegex(ValueError,'Invalid restored character'):
            FieldEventCompiler(bundle(bytes.fromhex('fedb 0b80 00')),field=15).compile()
        with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):
            FieldEventCompiler(bundle(bytes.fromhex('fedb 0404 00')),field=15).compile()

    def test_weight_query_resolves_a_variable_character_at_execution(self):
        # fe 69 (8008a6e0): var[0x40c] = weight of the character in var[0x42].
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe69 0c04 4200 00')),field=15).compile()['flow']
        edges=flow['nodes']['pc.0000']['transitions']
        weigh=lambda character:[dict(op='copy',path=['vars','1036'],value_path=['character_stats',character,'weight_base']),dict(op='math',path=['vars','1036'],operator='add',value_path=['character_stats',character,'weight_extra'],bits=16,signed=False)]
        self.assertEqual(edges[3],dict(automatic=True,when=dict(path=['vars','66'],value=3),effects=weigh('3'),to='pc.0006'))
        # 8008cf3c: ff is the third party slot's character.
        self.assertEqual(edges[11+22+5],dict(automatic=True,when={'all':[dict(path=['vars','66'],value=0xff),dict(path=['party','2'],value=5)]},effects=weigh('5'),to='pc.0006'))
        # fc and empty party slots select no record and store zero.
        self.assertEqual([edge['when'] for edge in edges[44:48]],[dict(path=['vars','66'],value=value) for value in (0xfc,0xfd,0xfe,0xff)])
        self.assertTrue(all(edge['effects']==[dict(op='set',path=['vars','1036'],value=0)] for edge in edges[44:48]))
        self.assertEqual(edges[-1]['end'],'invalid_weight_character')
        self.assertEqual(len(edges),49)

    def test_sound_volume_slide_binds_variable_operands(self):
        # fe 8c (8008f3d0): volume@2, channel pair@4, ticks@6.
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe8c 1004 0080 0080 00')),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='copy',path=['entities','0','query_color','r'],value_path=['vars','1040'],scale=1/127)])
        self.assertEqual(edge['commands'],[dict(type='sound.volume',args=dict(channel=0,ticks=0),args_from=dict(volume=['entities','0','query_color','r']),**{'await':False})])
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe8c 7f80 0404 0604 00')),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='sound.volume',args=dict(volume=1.0),args_from=dict(channel=['vars','1028'],ticks=['vars','1030']),**{'await':False})])

    def test_parent_selector_resolves_party_addresses_and_fe49_clears_it(self):
        # f9: parent = 8009cdb4 selector; fe 49 stores the 0xff "no parent".
        header=bytearray(0x84+3*64);struct.pack_into('<I',header,0x80,3)
        for operand,slot in ((0xff,'0'),(0xfe,'1'),(0xfd,'2')):
            flow=FieldEventCompiler(bytes(header)+bytes((0xf9,operand,0xfe,0x49,0)),field=69,actor=1).compile()['flow']
            edges=flow['nodes']['pc.0000']['transitions']
            self.assertEqual([edge.get('when') for edge in edges],[dict(path=['party_actors',slot],value=0),dict(path=['party_actors',slot],value=2),None])
            self.assertEqual(edges[1]['commands'],[dict(type='actor.parent',args=dict(actor='1',target='2'),**{'await':False})])
            self.assertEqual(edges[-1],dict(automatic=True,to='pc.0002'))
            clear=flow['nodes']['pc.0002']['transitions'][0]
            self.assertEqual(clear['commands'],[dict(type='actor.parent',args=dict(actor='1',target=''),**{'await':False})])
            self.assertEqual(clear['to'],'pc.0004')
        with self.assertRaisesRegex(ValueError,'Unresolved field parent actor selector'):
            FieldEventCompiler(bytes(header)+bytes((0xf9,3,0)),field=69,actor=1).compile()

    def test_flag_branch_follows_a_party_follower_to_its_live_actor(self):
        # fe 34: continue when flags0 & 0x0200 of party slot 1's actor, else jump.
        header=bytearray(0x84+2*64);struct.pack_into('<I',header,0x80,2)
        flow=FieldEventCompiler(bytes(header)+bytes.fromhex('fe 34 0002 fe 0800 00 00'),field=69).compile()['flow']
        edges=flow['nodes']['pc.0000']['transitions']
        self.assertEqual(edges[1],dict(automatic=True,when={'all':[dict(path=['party_actors','1'],value=1),dict(path=['entities','1','flags0'],op='mask',value=0x200)]},to='pc.0007'))
        self.assertEqual(edges[2:],[dict(automatic=True,when=dict(path=['party_actors','1'],value=candidate),to='pc.0008') for candidate in (0,1)])
        self.assertIn('pc.0007',flow['nodes']);self.assertIn('pc.0008',flow['nodes'])
        with self.assertRaisesRegex(ValueError,'surface-contact'):
            FieldEventCompiler(bytes(header)+bytes.fromhex('fe 36 0040 fd 0800 00 00'),field=69).compile()

    def test_angle_step_reads_operands_before_its_aliased_destination(self):
        # fe 72: var[0x400] = step angle var[0x400] toward var[0x402] by 0x20.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe 72 0004 0004 0204 2000 10 00')),field=70).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['to'],'pc.000b')
        effects=edge['effects']
        self.assertEqual(effects[0],dict(op='copy',path=['entities','0','turn_angle'],value_path=['vars','1024']))
        self.assertEqual({key:effects[-1][key] for key in ('op','path','value_path')},dict(op='copy',path=['vars','1024'],value_path=['entities','0','turn_angle']))
        self.assertFalse(any(effect['path']==['vars','1024'] for effect in effects[:-1]))
        self.assertIn(dict(op='math',path=['entities','0','turn_clamp'],operator='mul',bits=32,signed=True,value=0x20),effects)

    def test_point_distance_pairs_operands_like_the_source_handler(self):
        # fe 76: var[0x430] = |(D,E,F)-(A,B,C)|; flags 0x48 make A, E and F
        # immediates (0x08 covers both E and F in the source handler).
        code=bytes.fromhex('fe 76 3004 0500 2804 2a04 1604 1804 f9ff 48 00')
        flow=FieldEventCompiler(bundle(code),field=70).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['to'],'pc.0011')
        own=['entities','0'];coordinate=own+['query_coordinate']
        differences=[(edge['effects'][index],edge['effects'][index+1]) for index in (1,5,9)]
        self.assertEqual([(end.get('value',end.get('value_path')),start.get('value',start.get('value_path'))) for end,start in differences],
            [(['vars','1046'],5),(0x418,['vars','1064']),(-7,['vars','1066'])])
        self.assertTrue(all(start['op']=='math' and start['operator']=='sub' and start['bits']==16 and start['path']==coordinate for _,start in differences))
        self.assertEqual({key:edge['effects'][-1][key] for key in ('op','path','value_path')},dict(op='copy',path=['vars','1072'],value_path=own+['query_root']))

    def test_actor_distance_ignores_height_and_resolves_party_followers(self):
        # fe 38: var[0x452] = flat distance between self (fb) and actor 1.
        header=bytearray(0x84+2*64);struct.pack_into('<I',header,0x80,2)
        flow=FieldEventCompiler(bytes(header)+bytes.fromhex('fe 38 5204 fb 01 00'),field=70).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['to'],'pc.0006')
        own=['entities','0']
        self.assertEqual([effect['value_path'] for effect in edge['effects'] if effect['op']=='copy' and effect['path']==own+['query_coordinate']],[own+['position','x'],own+['position','z']])
        self.assertEqual([effect['value_path'] for effect in edge['effects'] if effect['op']=='copy' and effect['path']==own+['query_target_coordinate']],[['entities','1','position','x'],['entities','1','position','z']])
        self.assertEqual({key:edge['effects'][-1][key] for key in ('op','path','value_path','bits')},dict(op='copy',path=['vars','1106'],value_path=own+['query_root'],bits=16))
        # fe selects party slot 1's actor at execution; an empty slot stores 0.
        edges=FieldEventCompiler(bytes(header)+bytes.fromhex('fe 38 5204 fe ff 00'),field=70,player_actor=1).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual([edge.get('when') for edge in edges],[dict(path=['party_actors','1'],value=0),dict(path=['party_actors','1'],value=1),None])
        self.assertEqual(edges[0]['effects'][1]['value_path'],['entities','0','position','x'])
        self.assertEqual(edges[0]['effects'][2]['value_path'],['entities','1','position','x'])
        self.assertEqual(edges[-1]['effects'],[dict(op='set',path=['vars','1106'],value=0)])
        with self.assertRaisesRegex(ValueError,'two party followers'):
            FieldEventCompiler(bytes(header)+bytes.fromhex('fe 38 5204 fe fd 00'),field=70).compile()

    def test_fixed_point_scale_pair_reads_all_operands_before_storing(self):
        # fe d3: var[0x406] = (((220<<16)/0x7fff)*var[0x420])>>16, and the
        # same for var[0x408] from var[0x422].
        code=bytes.fromhex('fe d3 2004 2204 ffff ffff dc80 dc80 0604 0804 00')
        edge=FieldEventCompiler(bundle(code),field=70).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['to'],'pc.0012')
        first=['entities','0','query_value'];second=['entities','0','query_coordinate']
        def step(path,operator,**right):return dict(op='math',path=path,operator=operator,bits=32,signed=True,**right)
        self.assertEqual(edge['effects'][:10],[
            dict(op='set',path=first,value=220),step(first,'shift_left',value=16),step(first,'div',value=0x7fff),step(first,'mul',value_path=['vars','1056']),step(first,'shift_right',value=16),
            dict(op='set',path=second,value=220),step(second,'shift_left',value=16),step(second,'div',value=0x7fff),step(second,'mul',value_path=['vars','1058']),step(second,'shift_right',value=16)])
        self.assertEqual([(effect['path'],effect['value_path'],effect['bits']) for effect in edge['effects'][10:]],[(['vars','1030'],first,16),(['vars','1032'],second,16)])
        for divisor in ('0080','0004'):
            with self.assertRaisesRegex(ValueError,'unverified scale divisor'):
                FieldEventCompiler(bundle(bytes.fromhex('fe d3 2004 2204 '+divisor+' ffff dc80 dc80 0604 0804 00')),field=70).compile()

    def test_screen_sprite_block_allocates_draws_tints_and_frees(self):
        # fe d4 (80086fd0): modes 0/2 are 3 bytes; modes 1/3 are 11 bytes
        # with four 800acdec operands.
        code=bytes.fromhex('fe d4 00  fe d4 01 0080 0604 0804 0080  fe d4 01 1404 4081 2080 0180  fe d4 01 2080 0a80 0b80 0280'
                           '  fe d4 03 1404 0080 1804 ff80  fe d4 02 00')
        nodes=FieldEventCompiler(bundle(code),field=70).compile()['flow']['nodes']
        def edge(pc):return nodes[f'pc.{pc:04x}']['transitions'][0]
        self.assertEqual((edge(0)['commands'],edge(0)['to']),([dict(type='screen.sprites',args=dict(active=True),**{'await':False})],'pc.0003'))
        self.assertEqual(edge(3)['commands'],[dict(type='screen.sprite',args=dict(sprite=0,offset=[-4,-12]),args_from=dict(x=['vars','1030'],y=['vars','1032']),**{'await':False})])
        self.assertEqual(edge(3)['to'],'pc.000e')
        self.assertEqual(edge(14)['commands'],[dict(type='screen.sprite',args=dict(x=320,y=32,offset=[-4,-4]),args_from=dict(sprite=['vars','1044']),**{'await':False})])
        self.assertEqual(edge(25)['commands'][0]['args'],dict(sprite=32,x=10,y=11,offset=[0,0]))
        self.assertEqual(edge(36)['commands'],[dict(type='screen.sprite.color',args=dict(red=0,blue=255),args_from=dict(sprite=['vars','1044'],green=['vars','1048']),**{'await':False})])
        self.assertEqual((edge(47)['commands'],edge(47)['to']),([dict(type='screen.sprites',args=dict(active=False),**{'await':False})],'pc.0032'))
        for source,message in (('fe d4 01 2180 0080 0080 0080 00','outside the 33-entry block'),('fe d4 01 0080 0080 0080 0004 00','unimplemented variable command operand'),('fe d4 04 00','unknown screen sprite mode')):
            with self.assertRaisesRegex(ValueError,message):FieldEventCompiler(bundle(bytes.fromhex(source)),field=70).compile()

    def test_texture_file_upload_becomes_an_installed_patch(self):
        # fe 77 (8008a2e8): load (3 bytes), upload (12 bytes: file, x, y,
        # palette row, flags) and free (3 bytes); each ends the frame.
        code=bytes.fromhex('fe 77 00  fe 77 01 0c00 4001 0001 ff00 f0  fe 77 02 00')
        nodes=FieldEventCompiler(bundle(code),field=70).compile()['flow']['nodes']
        wait=dict(type='wait',args=dict(ticks=1),**{'await':True})
        self.assertEqual(nodes['pc.0000']['transitions'][0]['commands'],[wait])
        self.assertEqual(nodes['pc.0003']['transitions'][0]['commands'],[dict(type='textures.patch',args=dict(patch='tim.12.320.256.255'),**{'await':False}),wait])
        self.assertEqual(nodes['pc.0003']['transitions'][0]['source']['bytes'],'fe77010c0040010001ff00f0')
        self.assertEqual(nodes['pc.000f']['transitions'][0]['commands'],[wait])
        self.assertIn('pc.0012',nodes)
        for source,message in (('fe 77 00 00','unpaired texture file load'),('fe 77 00 fe 77 01 0c00 4001 0001 ff00 70 00','unpaired texture file load'),
                               ('fe 77 01 0c00 4001 0001 ff00 b0 00','unimplemented variable command operand'),('fe 77 01 0c00 4001 0001 1800 f0 00','invalid texture upload'),
                               ('fe 77 01 4500 c102 0001 0000 f0 00','screen picture upload away'),('fe 77 03 00','unknown texture upload phase')):
            with self.assertRaisesRegex(ValueError,message):FieldEventCompiler(bundle(bytes.fromhex(source)),field=70).compile()

    def test_screen_picture_upload_fades_in_and_out_over_the_field(self):
        # Field 394: fe 77 uploads file 0x45 to (704,256); fe 9d (8008f070,
        # mode 3) and fe 9c (8008efa0, mode 2) are 4 bytes and only store the
        # request 800a5924 serves after the frame. fe a3 (800881e8, 3 bytes)
        # saves or restores the particle page under the picture.
        code=bytes.fromhex('fe a3 00  fe 77 01 4500 c002 0001 0000 f0  fe 9d 2080  fe 9c 1080  fe a3 01 00')
        nodes=FieldEventCompiler(bundle(code),field=70).compile()['flow']['nodes']
        wait=dict(type='wait',args=dict(ticks=1),**{'await':True})
        self.assertEqual(nodes['pc.0000']['transitions'][0].get('commands',[]),[])
        self.assertEqual(nodes['pc.0000']['transitions'][0].get('effects',[]),[])
        self.assertEqual(nodes['pc.0003']['transitions'][0]['commands'],[dict(type='screen.picture.load',args=dict(picture='tim.69'),**{'await':False}),wait])
        self.assertEqual(nodes['pc.000f']['transitions'][0]['commands'],[dict(type='screen.picture',args=dict(mode='in',ticks=32),**{'await':False})])
        self.assertEqual(nodes['pc.0013']['transitions'][0]['commands'],[dict(type='screen.picture',args=dict(mode='out',ticks=16),**{'await':False})])
        self.assertEqual(nodes['pc.0017']['transitions'][0].get('commands',[]),[])
        self.assertIn('pc.001a',nodes)
        for source in ('fe 9d 0400 00','fe 9c 0080 00'):
            with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):FieldEventCompiler(bundle(bytes.fromhex(source)),field=70).compile()

    def test_field_change_transition_keeps_its_original_mode_and_duration(self):
        # Opcode 12 (80093200, 9 bytes) stores the mode and the duration that
        # 800a5c40 styles the change with; 98 leaves the defaults (2, 0x20).
        catalog=FieldEventCompiler(bundle(bytes.fromhex('12 8580 0180 0180 1080 00')),field=70).compile()
        edge=catalog['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0]['args'],dict(field=133,entry=1,mode=1,ticks=16))
        catalog=FieldEventCompiler(bundle(bytes.fromhex('12 8580 0180 0680 0080 00')),field=70).compile()
        self.assertEqual(catalog['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(field=133,entry=1,mode=6,ticks=0))
        for source,message in (('12 8580 0180 0780 1080 00','outside the original table'),('12 8580 0180 0280 0080 00','has no duration')):
            with self.assertRaisesRegex(ValueError,message):FieldEventCompiler(bundle(bytes.fromhex(source)),field=70).compile()

    def test_displayed_frame_dissolve_requests_screen_picture_mode_one(self):
        # fe 9b (8008ef5c, 4 bytes) stores mode 1 and the duration for
        # 800a5924, which copies the displayed frame to the picture and then
        # serves it as fe 9c's dissolve; it neither waits nor pauses scripts.
        catalog=FieldEventCompiler(bundle(bytes.fromhex('fe 9b 1e80 00')),field=70).compile()
        edge=catalog['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='screen.picture',args=dict(mode='dissolve',ticks=30),**{'await':False})])
        self.assertEqual(edge.get('effects',[]),[])
        for source in ('fe 9b 0400 00','fe 9b 0080 00'):
            with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):FieldEventCompiler(bundle(bytes.fromhex(source)),field=70).compile()

    def test_palette_row_fade_captures_scales_and_releases(self):
        # fe dd (800871b0): capture and scale are 7 bytes, release and the
        # bare frame end 3; only the scale continues within the frame.
        code=bytes.fromhex('fe dd 00 ea81 0280  fe dd 01 0180 0404  fe dd 01 0080 2080  fe dd 03  fe dd 02 00')
        nodes=FieldEventCompiler(bundle(code),field=70).compile()['flow']['nodes']
        wait=dict(type='wait',args=dict(ticks=1),**{'await':True})
        self.assertEqual(nodes['pc.0000']['transitions'][0]['commands'],[dict(type='textures.palette.capture',args=dict(row=490,rows=2),**{'await':False}),wait])
        self.assertEqual(nodes['pc.0007']['transitions'][0]['commands'],[dict(type='textures.palette.fade',args=dict(row=1),args_from=dict(factor=['vars','1028']),**{'await':False})])
        self.assertEqual(nodes['pc.0007']['transitions'][0]['to'],'pc.000e')
        self.assertEqual(nodes['pc.000e']['transitions'][0]['commands'],[dict(type='textures.palette.fade',args=dict(row=0,factor=32),**{'await':False})])
        self.assertEqual(nodes['pc.0015']['transitions'][0]['commands'],[wait])
        self.assertEqual(nodes['pc.0018']['transitions'][0]['commands'],[dict(type='textures.palette.release',args={},**{'await':False}),wait])
        self.assertIn('pc.001b',nodes)
        for source,message in (('fe dd 00 ff81 0280 00','palette capture outside VRAM'),('fe dd 00 ea81 0080 00','palette capture outside VRAM'),('fe dd 01 0004 2080 00','unimplemented variable command operand'),('fe dd 04 00','unknown palette fade mode')):
            with self.assertRaisesRegex(ValueError,message):FieldEventCompiler(bundle(bytes.fromhex(source)),field=70).compile()

    def test_scripted_party_follow_mode_uses_shared_commands(self):
        for opcode,immediate in ((0x43,True),(0x44,False)):
            flow=FieldEventCompiler(bundle(bytes((0xfe,opcode,0))),field=69).compile()['flow']
            self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'],[dict(type='party.follow_mode',args=dict(immediate=immediate),**{'await':False})])

    def test_party_script_recipients_resolve_live_field_addresses(self):
        for opcode,joined in ((7,None),(8,'running'),(9,'completed')):
            for operand,slot in ((0xfe,'1'),(0xfd,'2')):
                source=bytearray(bundle(bytes((opcode,operand,0x63,0))));struct.pack_into('<H',source,0x84+3*2,3)
                flow=FieldEventCompiler(bytes(source),field=69).compile()['flow']
                dispatch=flow['nodes']['pc.0000']['transitions']
                self.assertEqual(dispatch[0]['when'],dict(path=['party_actors',slot],value=0))
                request=flow['nodes'][dispatch[0]['to']]['transitions'][0]
                self.assertIn(dict(op='add',path=['requests','0.3','requested'],value=1),request['effects'])
                if joined:self.assertEqual(flow['nodes'][request['to']]['transitions'][0]['when']['path'],['requests','0.3',joined])
                self.assertEqual(dispatch[-1]['to'],'pc.0003')

    def test_gear_merchant_awaits_the_source_menu_before_continuing(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe5a0280fe8700')),field=71).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='gear_shop.open',args=dict(merchant=2),**{'await':True})])
        self.assertNotIn('menu_mode',[effect['path'][0] for effect in edge['effects']])
        self.assertIn(dict(op='set',path=['menu_open'],value=True),edge['effects'])
        self.assertEqual(edge['source']['bytes'],'fe5a0280')
        self.assertTrue(any(effect.get('path')==['menu_open'] and effect.get('value') is False for node in flow['nodes'].values() for transition in node['transitions'] for effect in transition.get('effects',[])))
        with self.assertRaisesRegex(ValueError,'Gear merchant'):FieldEventCompiler(bundle(bytes.fromhex('fe5a1e8000')),field=71).compile()

    def test_scripted_dismount_uses_a_bound_party_slot(self):
        for slot in range(3):
            edge=FieldEventCompiler(bundle(bytes((0xfe,0x20,slot,0))),field=66).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['commands'],[dict(type='actor.disembark',args=dict(actor='0',slot=slot),**{'await':False})])
        with self.assertRaisesRegex(ValueError,'Invalid scripted dismount'):
            FieldEventCompiler(bundle(bytes.fromhex('fe200300')),field=66).compile()

    def test_actor_initializers_preserve_source_order_across_expanded_waits(self):
        header=bytearray(0x104);struct.pack_into('<I',header,0x80,2)
        struct.pack_into('<H',header,0xc4,1)
        source=bytes(header)+bytes.fromhex('00 00')
        first=FieldEventCompiler(source,field=65,actor=0,slot=0).compile()['flow']
        second=FieldEventCompiler(source,field=65,actor=1,slot=0).compile()['flow']
        self.assertEqual(first['when'],dict(path=['entities','0','initialized'],value=False))
        self.assertEqual(second['when'],{'all':[dict(path=['entities','1','initialized'],value=False),dict(path=['entities','0','initialized'],value=True)]})

    def test_startup_pass_spends_no_frame_on_self_contained_yields(self):
        # 800a28d4 runs script 0 with 800affec clear: 59/5a/26 yields and 10 walk steps end nothing.
        def waits(code,slot=0):
            flow=FieldEventCompiler(bundle(bytes.fromhex(code)),field=69,slot=slot).compile()['flow']
            return flow,[command['args'].get('ticks','bound') for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='wait']
        self.assertEqual(waits('59 5a 260380 00')[1],[0,0,0])
        # The same instructions keep their frame in an update script.
        self.assertEqual(waits('59 5a 260380 00',slot=1)[1],[1,1,4])
        # A source loop or a count beyond the 0x400-execution budget (800a1ef8) is not a bounded pass.
        self.assertEqual(waits('260580 010000')[1],[6])
        self.assertEqual(waits('26ff87 00')[1],[2048])
        # A wait on a variable is not proven to finish in the pass; the rest of the startup keeps its frames.
        self.assertEqual(waits('260004 59 00')[1][-1],1)
        flow,_=waits('10 00 4000 4000 0000 e0 1001 00')
        snap=flow['nodes']['pc.0000.startup']['transitions']
        self.assertEqual(snap[0]['when'],{'all':[dict(path=['entities','0','destination',axis],value_path=['entities','0','position',axis]) for axis in ('x','z')]})
        self.assertEqual([command['type'] for command in snap[0]['commands']],['actor.position'])
        self.assertEqual(snap[0]['to'],'pc.000b')
        self.assertEqual(snap[1]['commands'][0]['type'],'actor.move')

    def test_each_source_instruction_counts_against_the_retail_per_frame_budget(self):
        # 800a2030 runs each actor through 800a1ec8 with limit 8 (800a2250); listed instructions raise the limit.
        flow=FieldEventCompiler(bundle(bytes.fromhex('59 010000')),field=69,slot=1).compile()['flow']
        self.assertEqual(flow['instruction_budget'],dict(group=0,per_tick=8,maximum=0x401))
        meters={name:[edge.get('meter') for edge in node['transitions']] for name,node in flow['nodes'].items()}
        self.assertEqual(meters['pc.0000'],[0]);self.assertEqual(meters['pc.0001'],[0])
        # Synthetic completion nodes are not instructions.
        self.assertTrue(all(value==[None] for name,value in meters.items() if not name.startswith('pc.000') or '.' in name[7:]))
        # The startup pass runs under its own budget (800a2de0) and an ending edge bounds nothing.
        flow=FieldEventCompiler(bundle(bytes.fromhex('59 5a 260380 00')),field=69,slot=0).compile()['flow']
        self.assertFalse([edge for node in flow['nodes'].values() for edge in node['transitions'] if 'meter' in edge])
        compiler=FieldEventCompiler(bundle(bytes.fromhex('fedd00 fedd02 9c c9000000 fec1 99 d2')),field=69,slot=1)
        raised=lambda pc,**edge:compiler.budget_raise(pc,edge)
        self.assertEqual([raised(0),raised(3),raised(6),raised(11),raised(13),raised(14)],[0x20,0,8,4,4,0x28])
        # C9 raises the limit only when the player is outside the trigger and the jump is taken (80095898).
        self.assertEqual([raised(7,when=dict(path=['x'],value=1)),raised(7,when={})],[0,1])

    def test_disabled_model_parent_is_removed_only_without_future_observers(self):
        from unittest.mock import patch
        from asset_pipeline.field_events import compile_disc_field
        header=bytearray(0x84+2*64);struct.pack_into('<I',header,0x80,2)
        struct.pack_into('<H',header,0x84,1);struct.pack_into('<2H',header,0xc4,10,14)
        script=bytes(header)+bytes.fromhex('00 fec500800180 2900 00 93008000 00')
        raw=bytearray(0x200);struct.pack_into('<I',raw,0x144,len(raw));struct.pack_into('<I',raw,0x14c,len(raw)+len(script));struct.pack_into('<I',raw,0x150,len(raw)+len(script));raw.extend(script)
        class Disc:
            def initial_campaign_state(self):return dict(party=[0],party_frame_mask=65535,available_party=[0],character_stats={},assigned_gears={},gold=0,inventory={},inventory_slots={},ammunition_counters=[100]*96)
            def field(self,number):return bytes(raw)
        original=FieldEventCompiler.compile
        for observer in (False,True):
            def compile_actor(compiler):
                result=original(compiler)
                if observer and compiler.actor==1 and compiler.slot==1:result['flow']['when']=dict(path=['entities','0','position','x'],value=0)
                return result
            with self.subTest(observer=observer),patch.object(FieldEventCompiler,'compile',compile_actor),patch('asset_pipeline.field_events.unpack',side_effect=lambda data:data),patch('asset_pipeline.text.messages',return_value=[]):
                program=compile_disc_field(Disc(),62,party=[0],initial_progress=43,reachable_only=True)
                parents=[command for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.parent']
                self.assertEqual(len(parents),int(observer))
                if observer:self.assertEqual(parents[0]['args'],dict(actor='0',target='1',node='Bone0'))

    def test_self_disable_before_release_finishes_its_slice(self):
        # 29 (8009dac4) sets the disabled bit without a yield flag; 800a1ec8 runs the following 00 (800a1b70) in the
        # same slice, so the request slot is released even though the entity is now skipped.
        from unittest.mock import patch
        from asset_pipeline.field_events import compile_disc_field
        def program(code):
            header=bytearray(0x84+64);struct.pack_into('<I',header,0x80,1);struct.pack_into('<3H',header,0x84,0,0,1)
            script=bytes(header)+bytes.fromhex(code)
            raw=bytearray(0x200);struct.pack_into('<I',raw,0x144,len(raw));struct.pack_into('<I',raw,0x14c,len(raw)+len(script));struct.pack_into('<I',raw,0x150,len(raw)+len(script));raw.extend(script)
            class Disc:
                def initial_campaign_state(self):return dict(party=[0],party_frame_mask=65535,available_party=[0],character_stats={},assigned_gears={},gold=0,inventory={},inventory_slots={},ammunition_counters=[100]*96)
                def field(self,number):return bytes(raw)
            with patch('asset_pipeline.field_events.unpack',side_effect=lambda data:data),patch('asset_pipeline.text.messages',return_value=[]):
                compiled=compile_disc_field(Disc(),62,party=[0],initial_progress=43,reachable_only=True)
            return next(flow for flow in compiled['catalog'] if flow['id'].endswith('.actor.0.script.2')),compiled['world']['requests']['0.2']
        flow,request=program('00 2900 00')
        edge=flow['nodes']['pc.0001']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='set',path=['requests','0.2','releasing'],value=True),dict(op='set',path=['entities','0','enabled'],value=False)])
        self.assertEqual(flow['pause_when']['any'][0],{'all':[dict(path=['entities','0','enabled'],value=False),dict(path=['requests','0.2','releasing'],value=False)]})
        self.assertIn(dict(op='set',path=['requests','0.2','releasing'],value=False),flow['on_end'])
        self.assertIs(request['releasing'],False)
        # A slice that goes on after disabling itself keeps the plain own-actor pause.
        flow,request=program('00 2900 59 00')
        self.assertEqual(flow['pause_when']['any'][0],dict(path=['entities','0','enabled'],value=False))
        self.assertNotIn('releasing',request)

    def test_dynamic_transport_camera_operands_bind_concrete_components(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('f2028002801e04058000')),field=56).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0]['args'],dict(amplitude=[2/64,0,2/64],ticks=5))
        self.assertEqual(edge['commands'][0]['args_from'],dict(amplitude_y=['entities','0','query_color','g']))
        self.assertEqual(edge['effects'],[dict(op='copy',path=['entities','0','query_color','g'],value_path=['vars','1054'],scale=-1/64)])
        edge=FieldEventCompiler(bundle(bytes.fromhex('b61004008000')),field=515).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0]['args'],dict(ticks=0))
        self.assertEqual(edge['effects'],[dict(op='copy',path=['entities','0','query_color','r'],value_path=['vars','1040'],scale=1/112)])

    def edge(self,code):
        return FieldEventCompiler(bundle(code+b'\0'),field=69).compile()['flow']['nodes']['pc.0000']['transitions'][0]

    def test_positional_sound_listener_and_radius_are_typed_field_state(self):
        self.assertEqual(self.edge(bytes.fromhex('fe8a0180'))['effects'],[dict(op='set',path=['presentation','sound_listener'],value=1)])
        self.assertEqual(self.edge(bytes.fromhex('fe989001'))['effects'],[dict(op='copy',path=['presentation','sound_radius'],value_path=['vars','400'])])
        self.assertEqual(self.edge(bytes.fromhex('fe98ff83'))['effects'],[dict(op='set',path=['presentation','sound_radius'],value=0x3ff)])

    def test_emitter_volume_may_come_from_a_script_variable(self):
        edge=self.edge(bytes.fromhex('fe13c5805404'))
        self.assertEqual(edge['effects'],[dict(op='copy',path=['entities','0','query_color','g'],value_path=['vars','1108'],scale=1/127)])
        self.assertEqual(edge['commands'],[dict(type='sound.play',args=dict(asset=0xc5,pan=0.0,channel=0,actor='0'),args_from=dict(volume=['entities','0','query_color','g']),**{'await':False})])

    def test_yggdrasil_position_and_travel_flags_store_immediates_or_variables_and_load_back(self):
        stored=self.edge(bytes.fromhex('feba0056000400320000b0'))['effects']
        self.assertEqual(stored,[dict(op='set',path=['world_map','yggdrasil','x'],value=0x5600),dict(op='copy',path=['world_map','yggdrasil','y'],value_path=['vars','1024'],bits=16,signed=False),
                                 dict(op='set',path=['world_map','yggdrasil','z'],value=0x3200),dict(op='set',path=['world_map','yggdrasil','heading'],value=0)])
        self.assertEqual(self.edge(bytes.fromhex('febc016080'))['effects'],[dict(op='set',path=['world_map','flags'],value=0x6001)])
        self.assertEqual(self.edge(bytes.fromhex('febb0004'))['effects'],[dict(op='copy',path=['vars','1024'],value_path=['world_map','flags'],rounding='floor',bits=16,signed=True)])
        self.assertEqual([e['path'] for e in self.edge(bytes.fromhex('feb90004020404040604'))['effects']],[['vars',str(v)] for v in (0x400,0x402,0x404,0x406)])

    def test_gear_query_reads_the_character_assignment(self):
        self.assertEqual(self.edge(bytes.fromhex('fec703800004'))['effects'],[dict(op='copy',path=['vars','1024'],value_path=['assigned_gears','3'],rounding='floor',bits=16,signed=True),dict(op='math',path=['vars','1024'],operator='bit_and',value=0xff,bits=16,signed=False)])
        self.assertEqual(self.edge(bytes.fromhex('fec7fc800004'))['effects'],[dict(op='set',path=['vars','1024'],value=0xff)])
        self.assertEqual(self.edge(bytes.fromhex('fec703800480'))['effects'],[])
        with self.assertRaisesRegex(ValueError,'Gear query character'):self.edge(bytes.fromhex('fec7ff800004'))

    def test_opcode_ca_stores_the_source_octant_angle(self):
        self.assertEqual(self.edge(bytes.fromhex('ca00040204040400'))['effects'],
                         [dict(op='angle',path=['vars','1024'],table_path=['angle_table'],y_path=['vars','1026'],x_path=['vars','1028'],bits=16,signed=True)])
        self.assertEqual(self.edge(bytes.fromhex('ca0004fdff050060'))['effects'],[dict(op='angle',path=['vars','1024'],table_path=['angle_table'],y=-3,x=5,bits=16,signed=True)])

    def test_script_tables_read_constant_or_indexed_source_halfwords(self):
        table=b'\0\0'+struct.pack('<hh',-2,7)  # terminator, padding, then the table at 0x0a
        self.assertEqual(self.edge(bytes.fromhex('490a000004028001')+table)['effects'],[dict(op='set',path=['vars','1024'],value=7)])
        self.assertEqual(self.edge(bytes.fromhex('490a000004020401')+table)['effects'],[dict(op='copy',path=['vars','1024'],value_path=['script_tables','a'],index_path=['vars','1026'],rounding='floor',bits=16,signed=True)])

    def test_panorama_distance_parameters_include_the_zero_reset(self):
        for step,offset in ((32,0),(0,0),(16,128)):
            code=bytes.fromhex('fe82')+struct.pack('<12H',*([0x8000]*10+[step|0x8000,offset|0x8000]))+bytes(1)
            args=FieldEventCompiler(bundle(code),field=515).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]['args']
            self.assertEqual(args['panorama_distance_step'],step/64)
            self.assertEqual(args['panorama_distance_offset'],offset/64)

    def test_live_camera_queries_leave_interpolation_points_untouched(self):
        for opcode,component in ((0xa8,'target'),(0xa9,'eye')):
            flow=FieldEventCompiler(bundle(bytes([0xfe,opcode])+struct.pack('<3H',0x400,0x402,0x404)+b'\0'),field=55).compile()['flow']
            edge=flow['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['commands'],[])
            self.assertEqual([(e['value_path'],e['scale']) for e in edge['effects']], [(['presentation','camera',component,'current',axis],scale) for axis,scale in (('x',64),('z',64),('y',-64))])

    def test_ordering_table_boundary_is_the_camera_depth_limit(self):
        self.assertEqual(self.edge(bytes.fromhex('fe6aff8f'))['commands'],[dict(type='camera.depth_limit',args=dict(slot=4095),**{'await':False})])
        self.assertEqual(self.edge(bytes.fromhex('fe6a8082'))['commands'],[dict(type='camera.depth_limit',args=dict(slot=0x280),**{'await':False})])
        self.assertEqual(self.edge(bytes.fromhex('fe6a0004'))['commands'],[dict(type='camera.depth_limit',args={},args_from=dict(slot=['vars','1024']),**{'await':False})])
        with self.assertRaisesRegex(ValueError,'4096 slots'):self.edge(bytes.fromhex('fe6a0090'))

    def test_battle_entry_mode_selects_the_encounter_or_scripted_register(self):
        self.assertEqual(self.edge(bytes.fromhex('feb8000380'))['effects'],[dict(op='set',path=['battle_entry','encounter'],value=3)])
        self.assertEqual(self.edge(bytes.fromhex('feb8010280'))['effects'],[dict(op='set',path=['battle_entry','scripted'],value=2)])
        self.assertEqual(self.edge(bytes.fromhex('feb8070004'))['effects'],[dict(op='copy',path=['battle_entry','scripted'],value_path=['vars','1024'],bits=8,signed=False)])
        with self.assertRaisesRegex(ValueError,'unknown battle entry mode 6'):self.edge(bytes.fromhex('feb8010680'))

    def test_battle_launches_select_their_entry_mode_register(self):
        scripted=dict(op='copy',path=['battle_entry','selected'],value_path=['battle_entry','scripted'])
        self.assertEqual(self.edge(bytes.fromhex('710280'))['effects'],[dict(op='set',path=['battle_transition','pending'],value=True),scripted])
        self.assertEqual(FieldEventCompiler(bundle(bytes.fromhex('fe84 0880 0080 ffff 0080 00')),field=22).compile()['flow']['nodes']['pc.0000']['transitions'][0]['effects'],[scripted])
        launch=FieldEventCompiler.encounter_rules([1]*16)['catalog'][1]['nodes']['battle']['transitions'][0]
        self.assertEqual(launch['effects'][-1],dict(op='copy',path=['battle_entry','selected'],value_path=['battle_entry','encounter']))
        self.assertEqual([command['type'] for command in launch['commands']],['music.play','battle.play'])

    def test_random_encounters_keep_the_field_music_for_the_return(self):
        check=FieldEventCompiler.encounter_rules([1]*16)['catalog'][1]['nodes']
        # 80070960 fills the encounter music table with 0x1d; 800783d0 keeps the piece that was playing.
        self.assertEqual(check['battle']['transitions'][0]['commands'][0],dict(type='music.play',args=dict(asset='29',suspend=True)))
        # 80085e74: 80039b68(kept handle, 7f, f0).
        self.assertEqual(check['returned']['transitions'][0]['commands'],[dict(type='music.resume',args=dict(volume=1,ticks=240))])
        # Scripted launches leave the music to the field script.
        self.assertEqual(self.edge(bytes.fromhex('710280'))['commands'][0]['type'],'battle.play')

    def test_the_title_field_stops_the_music_in_front_of_its_menu(self):
        # 8008f76c with operand ff: 8001b66c stops the piece the field start chose after a lost battle (8007908c).
        edge=FieldEventCompiler(bundle(bytes.fromhex('75ff80 00'))).compile()['catalog'][1]['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='music.stop',args={},**{'await':False})])
        with self.assertRaisesRegex(ValueError,'starts no music'):FieldEventCompiler(bundle(bytes.fromhex('750e80 00'))).compile()

    def test_music_transposition_is_signed_semitones_on_the_tempo_clock(self):
        self.assertEqual(self.edge(bytes.fromhex('fe0ffeff0100c0'))['commands'],[dict(type='music.transpose',args=dict(semitones=-2,ticks=1),**{'await':False})])
        self.assertEqual(self.edge(bytes.fromhex('fe0fe5ffb80bc0'))['commands'],[dict(type='music.transpose',args=dict(semitones=-27,ticks=375),**{'await':False})])
        self.assertEqual(self.edge(bytes.fromhex('fe0f01000000c0'))['commands'],[dict(type='music.transpose',args=dict(semitones=1,ticks=0),**{'await':False})])
        with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):self.edge(bytes.fromhex('fe0f0004010040'))
        with self.assertRaisesRegex(ValueError,'unsupported music transposition'):self.edge(bytes.fromhex('fe0f31000100c0'))

    def test_thames_and_drift_cells_load_into_variables_and_store_with_trailing_flags(self):
        loads=lambda code:[(e['path'],e['value_path']) for e in self.edge(bytes.fromhex(code))['effects']]
        self.assertEqual(loads('fed528042a04'),[(['vars','1064'],['world_map','thames','x']),(['vars','1066'],['world_map','thames','z'])])
        self.assertEqual(loads('fed63e044004'),[(['vars','1086'],['world_map','drift','x']),(['vars','1088'],['world_map','drift','z'])])
        # The flags byte is read three bytes past the seven-byte instruction.
        stored=self.edge(bytes.fromhex('fed7341200040000000080'))['effects']
        self.assertEqual(stored,[dict(op='set',path=['world_map','drift','x'],value=0x1234),dict(op='copy',path=['world_map','drift','z'],value_path=['vars','1024'],bits=16,signed=False),
                                 dict(op='set',path=['world_map','drift','low_z'],value=0),dict(op='set',path=['world_map','drift','placed'],value=0),dict(op='set',path=['world_map','drift','script_mark'],value=1)])
        with self.assertRaisesRegex(ValueError,'truncated operand'):self.edge(bytes.fromhex('fed734120004c0'))

    def test_character_record_copy_is_one_roster_overwrite(self):
        self.assertEqual(self.edge(bytes.fromhex('fed002800980'))['commands'],[dict(type='roster.overwrite',args=dict(source=2,destination=9),**{'await':False})])
        with self.assertRaisesRegex(ValueError,'invalid character record copy'):self.edge(bytes.fromhex('fed002800280'))
        with self.assertRaisesRegex(ValueError,'invalid character record copy'):self.edge(bytes.fromhex('fed002800b80'))
        with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):self.edge(bytes.fromhex('fed000040980'))

    def test_relative_walks_share_destination_and_optional_native_limit(self):
        commands=[];effects=[]
        for code in ('4e0000d8ffc000','4f0000d8ffc0088000'):
            edge=FieldEventCompiler(bundle(bytes.fromhex(code)),field=50).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            commands.append(edge['commands'][0]);effects.append(edge['effects'])
        self.assertEqual(effects[0],effects[1])
        self.assertEqual(commands[0]['args'],dict(actor='0',follow_surface=True))
        self.assertEqual(commands[1]['args'],dict(actor='0',follow_surface=True,max_ticks=8))
        self.assertTrue(commands[0]['await'])

    def test_relative_3d_walk_keeps_source_height_and_native_limit(self):
        for opcode in (0x50,0x51):
            code=bytes((opcode,))+struct.pack('<2hBh',32,-24,0xe0,16)+(struct.pack('<H',0x8008) if opcode==0x51 else b'')+bytes(1)
            edge=FieldEventCompiler(bundle(code),field=64).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual([effect['value'] for effect in edge['effects'] if effect['op']=='math'],[32,-24,-16])
            self.assertEqual(edge['commands'][0]['args'],dict(actor='0',follow_surface=False,has_height=True,**(dict(max_ticks=8) if opcode==0x51 else {})))

    def test_animation_signal_table_is_finite_and_out_of_range_fails(self):
        code=bytes.fromhex('a60004 010900 010a00 00 00')
        flow=FieldEventCompiler(bundle(code),field=64).compile()['flow'];edges=flow['nodes']['pc.0000']['transitions']
        self.assertEqual([edge['to'] for edge in edges[:-1]],['pc.0003','pc.0006'])
        self.assertEqual(edges[-1]['effects'][0]['maximum'],1)
        self.assertEqual(edges[-1]['effects'][0]['path'],['vars','1024'])

    def test_interpolated_walks_share_height_and_optional_native_limit(self):
        commands=[];effects=[]
        for opcode in (0x10,0x11):
            code=bytes([opcode,0])+struct.pack('<3h',2000,0,-500)+bytes([0xe0,opcode,1])+(struct.pack('<H',0x800a) if opcode==0x11 else b'')+b'\0'
            # An update script: a startup walk runs inside the startup pass (test_startup_pass_...).
            edge=FieldEventCompiler(bundle(code),field=50,slot=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            commands.append(edge['commands'][0]);effects.append(edge['effects'])
        self.assertEqual(effects[0],effects[1])
        self.assertEqual(commands[1]['args'],dict(actor='0',speed=1.875,has_height=True,follow_surface=False,max_ticks=10))
        self.assertNotIn('max_ticks',commands[0]['args'])

    def test_live_sound_pan_binds_the_actual_script_word(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe634404038000')),field=50).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='copy',path=['entities','0','query_color','r'],value_path=['vars','1092'],scale=1/64,offset=-1)])
        self.assertEqual(edge['commands'][0]['args'],dict(channel=3))
        self.assertEqual(edge['commands'][0]['args_from'],dict(pan=['entities','0','query_color','r']))

    def test_texture_strip_commands_preserve_source_velocity_and_bank(self):
        code=bytes.fromhex('da e001 c000 2000 4000 2000 e001 8000 1000 fe40 0080 1f80 e6ff 00');animations=[]
        flow=FieldEventCompiler(bundle(code),field=49,texture_animations=animations).compile()['flow']
        self.assertEqual(animations,[dict(actor=0,pc=0,parameters=[480,192,32,64,32,480,128,16])])
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(animation='0'))
        self.assertEqual(flow['nodes']['pc.0011']['transitions'][0]['commands'][0]['args'],dict(animation='0',strip=31,velocity=-26))
        with self.assertRaisesRegex(ValueError,'Unbound texture strip'):
            FieldEventCompiler(bundle(bytes.fromhex('fe40 0080 0080 e6ff 00')),field=49).compile()

    def test_sprite_page_tables_are_recorded_for_the_installer(self):
        # fe a7 in field 180 (US800889bc): pages 1 and 2 at (320,256) and (384,256); fe a6 page 1 only.
        pages=[]
        FieldEventCompiler(bundle(bytes.fromhex('fea7 1580 0080 1680 0080 fea6 0e80 0080 fea6 1580 2000 00')),field=49,sprite_pages=pages).compile()
        self.assertEqual(pages,[dict(actor=0,pc=0,pages={'1':[320,256],'2':[384,256]}),dict(actor=0,pc=10,pages={'1':[896,0]}),dict(actor=0,pc=16,pages=None)])

    def test_fog_distances_bind_original_variable_words(self):
        code=bytes([0xe5])+struct.pack('<8H',*([0x805a]*3+[0x8082]*3+[1024,1026]))+bytes([0])
        edge=FieldEventCompiler(bundle(code),field=49).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        fog=edge['commands'][0]
        self.assertEqual(fog['args'],dict(color=[130/255]*3,distance_scale=1/64,minimum_span=100/64))
        self.assertEqual(fog['args_from'],dict(near=['vars','1024'],far=['vars','1026']))

    def test_live_light_colour_binds_the_source_signed_word(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe3e 0000 0e04 e803 e803 b0 00')),field=26).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0]['args'],dict(id='0',color_space='linear',green=1000/4096,blue=1000/4096))
        self.assertEqual(edge['commands'][0]['args_from'],dict(red=['entities','0','query_color','r']))
        self.assertEqual(edge['effects'],[dict(op='copy',path=['entities','0','query_coordinate'],value_path=['vars','1038'],bits=16,signed=True),dict(op='copy',path=['entities','0','query_color','r'],value_path=['entities','0','query_coordinate'],scale=1/4096)])

    def test_gear_heading_ownership_has_a_shared_presentation_command(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe4600 fe4601 00')),field=24).compile()['flow']
        for key,enabled in (('pc.0000',True),('pc.0003',False)):
            edge=flow['nodes'][key]['transitions'][0]
            self.assertEqual(edge['commands'][0]['args'],dict(actor='0',anchor='Gear',offset=math.pi,enabled=enabled))
            self.assertEqual(edge['effects'][0]['path'],['entities','0','flags4'])
            self.assertEqual(edge['effects'][0]['value'],0x20000 if enabled else 0xfffdffff)

    def test_distance_light_profile_and_anchor_use_original_coordinate_order(self):
        code=bytes.fromhex('fe88 0000 a00f a00f a00f f401 f401 f401 a00f ff fe89 0000 59fc d800 21ff f0 00 00')
        flow=FieldEventCompiler(bundle(code),field=28).compile()['flow']
        profile=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(profile,dict(type='lighting.distance',args=dict(id='0',start_color=[3500/4096]*3,end_color=[0,0,0],distance=62.5,quantum=1/64,color_space='linear'),**{'await':False}))
        anchor=flow['nodes']['pc.0013']['transitions'][0]['commands'][0]
        self.assertEqual(anchor['args'],dict(id='0',origin=[-935/64,223/64,216/64],actor='0',enabled=True,color_space='linear'))

    def test_camp_distance_checks_install_the_source_square_root_table(self):
        from unittest.mock import patch
        from asset_pipeline.field_events import compile_disc_field
        script=bundle(bytes.fromhex('89000180060000'))
        raw=bytearray(0x160)
        for offset,value in ((0x144,len(raw)),(0x14c,len(raw)+len(script)),(0x150,len(raw)+len(script))):struct.pack_into('<I',raw,offset,value)
        raw.extend(script)
        executable=bytearray(2048);struct.pack_into('<I',executable,24,0x80056a00);executable.extend(struct.pack('<192h',*range(192)))
        class Disc:
            def initial_campaign_state(self):return dict(party=[0],party_frame_mask=65535,available_party=[0],character_stats={},assigned_gears={},gold=0,inventory={},inventory_slots={},ammunition_counters=[100]*96)
            def field(self,number):return bytes(raw)
            def executable(self):return bytes(executable)
        with patch('asset_pipeline.field_events.unpack',side_effect=lambda data:data),patch('asset_pipeline.text.messages',return_value=[]):program=compile_disc_field(Disc(),25,party=[0],reachable_only=True)
        self.assertEqual(program['field_rules']['square_roots'],list(range(192)))

    def test_clearing_script_slots_preserves_actor_updates_and_collision_flags(self):
        edge=FieldEventCompiler(bundle(bytes([0x92])),field=22,slot=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='add',path=['entities','0','script_generation'],value=1)])
        self.assertEqual(edge['end'],'stopped')

    def test_sound_volume_uses_the_source_volume_then_channel_order(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe62 0a80 0380 00')),field=23).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='sound.volume',args=dict(volume=10/127,channel=3),**{'await':False})])
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe62 1c04 0380 00')),field=23).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0]['args'],dict(channel=3))
        self.assertEqual(edge['effects'],[dict(op='copy',path=['entities','0','query_color','r'],value_path=['vars','1052'],scale=1/127)])
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe8c 7f80 0380 e883 00')),field=24).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='sound.volume',args=dict(volume=1,channel=3,ticks=1000),**{'await':False})])

    def test_field_bank_loading_lowers_to_typed_selection_and_resident_completion(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('feb0 00 0380 0480 feb0 01 74 2c81 00')),field=23).compile()['flow']
        first=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(first['effects'],[dict(op='set',path=['audio_bank'],value=4)])
        self.assertEqual(first['to'],'pc.0007')
        self.assertEqual(flow['nodes']['pc.0007']['transitions'][0]['to'],'pc.000a')
        self.assertEqual(flow['nodes']['pc.000a']['transitions'][0]['commands'][0]['args']['asset'],300)

    def test_local_bank_load_excludes_unreachable_sound_installations(self):
        from unittest.mock import patch
        from asset_pipeline.field_events import compile_disc_field
        script=bundle(bytes.fromhex('feb0 00 0380 0480 feb0 01 74 2c81 feb0 00 0380 0380 00'))
        raw=bytearray(0x160)
        for offset,value in ((0x144,len(raw)),(0x14c,len(raw)+len(script)),(0x150,len(raw)+len(script))):struct.pack_into('<I',raw,offset,value)
        raw.extend(script)
        class Disc:
            def initial_campaign_state(self):return dict(party=[0],party_frame_mask=65535,available_party=[0],character_stats={},assigned_gears={},gold=0,inventory={},inventory_slots={},ammunition_counters=[100]*96)
            def field(self,number):return bytes(raw)
        with patch('asset_pipeline.field_events.unpack',side_effect=lambda data:data),patch('asset_pipeline.text.messages',return_value=[]):program=compile_disc_field(Disc(),23,party=[0],reachable_only=True)
        self.assertEqual(program['audio_requests'],[('field_sound',(4<<16)|300,'sound/field-bank-4.300')])
        sounds=[c['args']['asset'] for f in program['catalog'] for n in f['nodes'].values() for e in n['transitions'] for c in e.get('commands',[]) if c['type']=='sound.play']
        self.assertEqual(set(sounds),{'field-bank-4.300'})

    def test_variable_bank_load_installs_each_literal_the_variable_receives(self):
        # Fields 321/725: 35 stores a literal bank in a variable that fe b0
        # (8008aacc) then names; 0x83 is index 3+0x1f of directory 0x2d.
        from unittest.mock import patch
        from asset_pipeline.field_events import compile_disc_field
        script=bundle(bytes.fromhex('35 b404 8300 40  feb0 00 0380 b404 feb0 01 74 2c81 00'))
        raw=bytearray(0x160)
        for offset,value in ((0x144,len(raw)),(0x14c,len(raw)+len(script)),(0x150,len(raw)+len(script))):struct.pack_into('<I',raw,offset,value)
        raw.extend(script)
        class Disc:
            def initial_campaign_state(self):return dict(party=[0],party_frame_mask=65535,available_party=[0],character_stats={},assigned_gears={},gold=0,inventory={},inventory_slots={},ammunition_counters=[100]*96)
            def field(self,number):return bytes(raw)
        with patch('asset_pipeline.field_events.unpack',side_effect=lambda data:data),patch('asset_pipeline.text.messages',return_value=[]):program=compile_disc_field(Disc(),23,party=[0],reachable_only=True)
        # The literal stored before the load is the only bank this sound plays from.
        self.assertEqual(sorted(program['audio_requests']),[('field_sound',(0x83<<16)|300,'sound/field-bank-131.300')])
        loads=[e for f in program['catalog'] for n in f['nodes'].values() for t in n['transitions'] for e in t.get('effects',[]) if e.get('path')==['audio_bank']]
        self.assertEqual(loads,[dict(op='copy',path=['audio_bank'],value_path=['vars','1204'])])

    def test_field_colour_bytes_narrow_before_normalized_tint_conversion(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe9a 03 00 0404 2880 2880 00')),field=25).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'][0],dict(op='copy',path=['entities','0','query_coordinate'],value_path=['vars','1028'],bits=8,signed=False))
        self.assertEqual(edge['effects'][1],dict(op='copy',path=['entities','0','query_color','r'],value_path=['entities','0','query_coordinate'],scale=1/128))
        self.assertEqual(edge['commands'][0]['args'],dict(actor='0',green=40/128,blue=40/128,second_green=40/128,second_blue=40/128))

    def test_actor_colour_for_a_party_slot_resolves_the_slot_actor(self):
        for selector,slot in ((0xfe,'1'),(0xfd,'2')):
            nodes=FieldEventCompiler(bundle(bytes.fromhex('fe9a03')+bytes((selector,))+bytes.fromhex('5080 5080 5080 00')),field=25).compile()['flow']['nodes']
            edges=nodes['pc.0000']['transitions']
            self.assertEqual(edges[0]['when'],dict(path=['party_actors',slot],value=0))
            self.assertEqual(edges[0]['commands'][0]['args'],dict(actor='0',red=80/128,green=80/128,blue=80/128,second_red=80/128,second_green=80/128,second_blue=80/128))
            self.assertNotIn('commands',edges[-1]);self.assertEqual(edges[-1]['to'],edges[0]['to'])

    def test_the_authored_leader_actor_can_follow_three_scene_controllers(self):
        from unittest.mock import patch
        from asset_pipeline.field_events import compile_disc_field
        header=bytearray(0x84+5*64);struct.pack_into('<I',header,0x80,5);struct.pack_into('<2H',header,0x84+4*64,1,5)
        script=bytes(header)+bytes.fromhex('00 16008000 9a018000')
        raw=bytearray(0x160);struct.pack_into('<I',raw,0x144,len(raw));struct.pack_into('<I',raw,0x14c,len(raw)+len(script));struct.pack_into('<I',raw,0x150,len(raw)+len(script));raw.extend(script)
        class Disc:
            def initial_campaign_state(self):return dict(party=[0],party_frame_mask=65535,available_party=[0],character_stats={},assigned_gears={},gold=0,inventory={},inventory_slots={},ammunition_counters=[100]*96)
            def field(self,number):return bytes(raw)
        with patch('asset_pipeline.field_events.unpack',side_effect=lambda data:data),patch('asset_pipeline.text.messages',return_value=[]):program=compile_disc_field(Disc(),15,party=[0],reachable_only=True)
        self.assertEqual(program['source']['player_actor'],4)
        commands=[c for f in program['catalog'] for n in f['nodes'].values() for e in n['transitions'] for c in e.get('commands',[])]
        self.assertEqual([c['args']['actor'] for c in commands if c['type']=='camera.follow'],['4'])
        checkpoint=next(f for f in program['catalog'] if f['id']=='field.checkpoint')
        self.assertEqual(checkpoint['nodes']['restore']['transitions'][0]['effects'][0]['path'],['entities','4','position'])
        source=next(f for f in program['catalog'] if f['id']=='field.source_tick')
        self.assertEqual([e['value_path'] for e in source['nodes']['publish']['transitions'][0]['effects'][:3]],[['player','position',axis] for axis in ('x','z','y')])

    def test_aftermath_character_membership_uses_the_live_party(self):
        source=bundle(bytes.fromhex('160280 00'))
        edge=FieldEventCompiler(source,field=3,actor=0,party=[0]).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual(len(edge),2)
        self.assertEqual(edge[0]['when'],dict(path=['party'],op='contains',value=2))
        self.assertEqual(edge[0]['commands'],[dict(type='actor.character',args=dict(actor='0',asset=2))])

    def test_restore_gears_writes_only_canonical_hp_and_fuel(self):
        with self.assertRaisesRegex(ValueError,'installed roster assignments'):
            FieldEventCompiler(bundle(bytes.fromhex('fea4 00')),field=3).compile()
        edge=FieldEventCompiler(bundle(bytes.fromhex('fea4 00')),field=3,gear_owners=(0,2)).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['to'],'pc.0002');self.assertEqual(edge['commands'],[])
        self.assertEqual(edge['effects'],[dict(op='copy',path=['character_stats',str(character),current],value_path=['character_stats',str(character),maximum]) for character in (0,2) for current,maximum in (('gear_hp','gear_max_hp'),('gear_fuel','gear_max_fuel'))])

    def test_encounter_configuration_finishes_timer_rng_before_next_instruction(self):
        compiled=FieldEventCompiler(bundle(bytes.fromhex('f7f0800280 430004 00')),field=15).compile()
        nodes=compiled['flow']['nodes'];edge=nodes['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[
            dict(op='set',path=['encounters','period'],value=240),
            dict(op='set',path=['encounters','count'],value=2),
            dict(op='set',path=['encounters','reset_requested'],value=True),
        ])
        self.assertEqual(edge['to'],'pc.0000.joining')
        self.assertEqual(nodes['pc.0000.joining']['transitions'],[
            dict(automatic=True,when=dict(path=['encounters','reset_requested'],value=False),to='pc.0005')
        ])
        self.assertEqual(nodes['pc.0005']['transitions'][0]['effects'][0]['op'],'random')

    def test_f6_sprite_motion_mode_preserves_facing_and_only_mode_zero_clears_horizontal_motion(self):
        mode2=FieldEventCompiler(bundle(bytes((0xf6,2,0))),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(mode2['effects'],[dict(op='math',path=['entities','0','flags4'],operator='bit_or',value=0x80000,bits=32,signed=False)])
        self.assertEqual(mode2['commands'],[])
        mode0=FieldEventCompiler(bundle(bytes((0xf6,0,0))),field=14).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual(mode0[0]['when'],dict(path=['entities','0','flags4'],op='mask',value=0x80000))
        self.assertEqual(mode0[0]['effects'][0]['value'],0xfff7ffff)
        self.assertEqual(mode0[0]['commands'][1]['args'],dict(actor='0',velocity_x=0,velocity_z=0))
        self.assertEqual(len(mode0[1]['commands']),1)
        for mode in range(3,256):
            ignored=FieldEventCompiler(bundle(bytes((0xf6,mode,0))),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(ignored['commands'],[]);self.assertEqual(ignored['effects'],[])

    def test_title_black_backdrop_keeps_its_source_width_without_requiring_a_field_panorama(self):
        source=bytes.fromhex('fe82')+struct.pack('<12H',*([0x8000]*9+[0x8100,0x8000,0x8000]))+bytes((0,))
        result=FieldEventCompiler(bundle(source)).compile()
        edge=result['catalog'][1]['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[])
        self.assertEqual(edge['to'],'pc.001a')
        self.assertNotIn('field_82',str(result['world']))
        colored=bytearray(source);struct.pack_into('<H',colored,2,0x8001)
        with self.assertRaisesRegex(ValueError,'colored title gradient'):FieldEventCompiler(bundle(colored)).compile()
        field=FieldEventCompiler(bundle(source),field=16).compile()
        self.assertEqual(field['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]['args']['lower_anchor_scale'],1)

    def test_zero_height_panorama_does_not_request_a_texture_rectangle(self):
        source=bytes.fromhex('fe80')+struct.pack('<7H',0,0,320,0,0,0,0)+bytes(1)
        flow=FieldEventCompiler(bundle(source),field=53).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'],[])
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['to'],'pc.0010')

    def test_pause_control_is_a_source_input_flag_instead_of_an_opaque_presentation_array(self):
        for value in (0,1,255):
            result=FieldEventCompiler(bundle(bytes((0xfe,0xe0,value,0))),field=5).compile()
            self.assertEqual(result['flow']['nodes']['pc.0000']['transitions'][0]['effects'],[dict(op='set',path=['pause_disabled'],value=bool(value))])

    def test_source_music_stop_sentinel_never_requests_an_audio_resource(self):
        # Noah field.cpp playMusic clears music before handling the 0xff no-load sentinel.
        for opcode in (0x72,0x75):
            for track in (0,51,255):
                result=FieldEventCompiler(bundle(bytes((opcode,track,0x80,0))),field=14).compile()
                commands=result['flow']['nodes']['pc.0000']['transitions'][0]['commands']
                expected=dict(type='music.stop',args={},**{'await':False}) if track==255 else dict(type='music.play',args=dict(asset=str(track)),**{'await':False})
                self.assertEqual(commands,[expected])

    def test_null_resident_sound_releases_only_the_selected_channel(self):
        for source,channel in ((bytes.fromhex('74008000'),3),
                               (bytes.fromhex('fe650080018000'),1),
                               (bytes.fromhex('fe66008040807f80028000'),2),
                               (bytes.fromhex('fe5d008040807f8000'),3)):
            edge=FieldEventCompiler(bundle(source),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['commands'],[dict(type='sound.stop',args=dict(channel=channel),**{'await':False})])
        played=FieldEventCompiler(bundle(bytes.fromhex('fe650180018000')),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(played['commands'][0]['type'],'sound.play')
        self.assertEqual(played['commands'][0]['args']['asset'],1)

    def test_mounting_addresses_the_active_roster_slot_and_source_location_words(self):
        for opcode,mounted in ((0x41,True),(0x42,False)):
            for operand,slot in ((0x8000,0),(0x8001,1),(0xffff,2)):
                result=FieldEventCompiler(bundle(bytes((0xfe,opcode))+struct.pack('<H',operand)+bytes((0,))),field=2).compile()
                edge=result['flow']['nodes']['pc.0000']['transitions'][0]
                self.assertEqual(edge['effects'],[dict(op='set',path=['party_state',str(slot),'mounted'],value=mounted),
                    *[dict(op='set',path=['vars',str(address)],value=value) for address,value in ((0x2a+slot*6,2),(0x2c+slot*6,0),(0x2e+slot*6,0))]])
                self.assertNotIn('commands',edge)

    def test_variable_mounting_clamps_every_selector_except_zero_and_one_to_slot_two(self):
        result=FieldEventCompiler(bundle(bytes.fromhex('fe41000400')),field=2).compile()
        edges=result['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual([edge['when'] for edge in edges],[dict(path=['vars','1024'],value=0),dict(path=['vars','1024'],value=1),{}])
        self.assertEqual([edge['effects'][0]['path'] for edge in edges],[['party_state',str(slot),'mounted'] for slot in range(3)])

    def test_dialogue_style_reset_does_not_close_an_existing_window(self):
        for operand in (0,1,255):
            edge=FieldEventCompiler(bundle(bytes((0xf4,operand,0))),field=4).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            if operand:
                self.assertEqual(edge['effects'],[dict(op='set',path=['entities','0','dialogue_style'],value=dict(x=0,y=0,width=0,height=0,flags=0))])
                self.assertEqual([c['type'] for c in edge['commands']],['wait'])
            else:
                self.assertEqual(edge['effects'],[])
                self.assertEqual(edge['commands'][0],dict(type='dialogue.close',args=dict(actor='0'),**{'await':False}))
            self.assertEqual(edge['commands'][-1],dict(type='wait',args=dict(ticks=1),**{'await':True}))

    def test_actor_flags_preserve_source_bits_instead_of_guessed_physics(self):
        for value,expected in ((0,0),(1,0x80),(2,0),(4,0x20),(8,0x10),(16,8),(32,4),(64,0x08000000),(127,0x080000bc)):
            edge=FieldEventCompiler(bundle(struct.pack('<BHB',0x20,value|0x8000,0)),field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['commands'],[])
            self.assertEqual(edge['effects'],[dict(op='math',path=['entities','0','flags0'],operator='bit_and',value=~0x080000bc,bits=32,signed=False),dict(op='math',path=['entities','0','flags0'],operator='bit_or',value=expected,bits=32,signed=False)])

    def test_variable_actor_flags_compile_to_native_predicates_and_mutations(self):
        result=FieldEventCompiler(bundle(struct.pack('<BHB',0x20,0x400,0)),field=1).compile()
        nodes=result['flow']['nodes']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['effects'][0]['value'],~0x080000bc)
        for index,(source,flag) in enumerate(((1,128),(4,32),(8,16),(16,8),(32,4),(64,0x08000000))):
            branch=nodes['pc.0000.flags.'+str(index)]['transitions'][0]
            self.assertEqual(branch['when'],dict(path=['unsigned_vars','1024'],op='mask',value=source))
            self.assertEqual(branch['effects'][0]['value'],flag)
        self.assertFalse(any(edge.get('commands') for node in nodes.values() for edge in node['transitions']))

    def test_visibility_uses_a_typed_result_before_branching(self):
        flow = FieldEventCompiler(bundle(bytes((0xfe,2,0,6,0,0,0))),field=1).compile()['flow']
        completed = flow['nodes']['pc.0000.waiting']['transitions'][0]
        self.assertEqual(completed['effects'],[dict(op='copy',path=['entities','0','query_visible'],scope='facts',value_path=['visible'])])
        branches = flow['nodes'][completed['to']]['transitions']
        self.assertEqual(branches[0]['when'],dict(path=['entities','0','query_visible'],value=True))
        self.assertTrue(all(edge['automatic'] for edge in branches))

    def test_deformation_strength_reads_the_unsigned_source_word(self):
        flow = FieldEventCompiler(bundle(struct.pack('<BHHB',0xdb,0x8000,0x400,0)),field=1).compile()['flow']
        command = flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(actor='0',index=0,divisor=4096,maximum=4095))
        self.assertEqual(command['args_from'],dict(value=['unsigned_vars','1024']))

    def test_trigonometry_is_direct_arithmetic_without_presentation_scratch(self):
        for opcode, shape in ((0x6d, 'sine'), (0x6e, 'cosine')):
            code = struct.pack('<BHHHB', opcode, 0x400, 1024, 17, 0x60) + bytes([0])
            edge = FieldEventCompiler(bundle(code), field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['effects'], [dict(op='wave', path=['vars','1024'], shape=shape, phase=1024, amplitude=17, period=4096, quantum=1/4096, rounding='floor')])
            self.assertFalse(edge['commands'])
            code = struct.pack('<BHHHB', opcode, 0x400, 0x402, 0x404, 0) + bytes([0])
            effect = FieldEventCompiler(bundle(code), field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]['effects'][0]
            self.assertEqual(effect['phase_path'], ['vars', '1026'])
            self.assertEqual(effect['amplitude_path'], ['vars', '1028'])

    def test_camera_duration_and_music_bind_native_owners_without_mirror_state(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('ac 80 0004 75 0580 00')), field=1).compile()['flow']
        tween = flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(tween['effects'], [])
        self.assertEqual(tween['commands'], [dict(type='camera.interpolate', args=dict(component='target', snap_start=True), args_from=dict(ticks=['vars','1024']), **{'await':False})])
        music = flow['nodes']['pc.0004']['transitions'][0]
        self.assertEqual(music['effects'], [])
        self.assertEqual(music['commands'], [dict(type='music.play', args=dict(asset='5'), **{'await':False})])

    def test_distortion_controls_preserve_wait_and_zero_fade_duration(self):
        for code,expected in [(bytes.fromhex('fe2700 0080 00'),dict(type='screen.distortion_stop',args=dict(ticks=1,release=False),**{'await':False})),
                              (bytes.fromhex('fe2701 00'),dict(type='screen.distortion_wait',args={},**{'await':True})),
                              (bytes.fromhex('fe2702 00'),dict(type='screen.distortion_stop',args=dict(ticks=0,release=False),**{'await':False})),
                              (bytes.fromhex('fe2703 00'),dict(type='screen.distortion_stop',args=dict(ticks=0,release=True),**{'await':False}))]:
            edge=FieldEventCompiler(bundle(code),field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['effects'],[])
            self.assertEqual(edge['commands'],[expected])

    def test_camera_unlock_and_sector_stops_are_native_policy(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('76 a1 1080 00')),field=1).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['effects'],[])
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'],[dict(type='camera.orbit_control',args=dict(enabled=True,step_radians=math.pi/4,ticks=8),**{'await':False})])
        self.assertEqual(flow['nodes']['pc.0001']['transitions'][0]['commands'],[dict(type='camera.orbit_stops',args=dict(mask=16),**{'await':False})])
        locked=FieldEventCompiler(bundle(bytes.fromhex('77 00')),field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(locked['effects'],[])
        self.assertEqual(locked['commands'],[dict(type='camera.orbit_control',args=dict(enabled=False,step_radians=math.pi/4,ticks=8),**{'await':False})])
        edge=FieldEventCompiler(bundle(bytes.fromhex('a1 0004 00')),field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='camera.orbit_stops',args={},args_from=dict(mask=['unsigned_vars','1024']),**{'await':False})])

    def test_title_initialization_does_not_create_a_campaign_roster_or_field_pause_flag(self):
        result=FieldEventCompiler(bundle(bytes.fromhex('fe410080 fee001 00'))).compile()
        edges=result['catalog'][1]['nodes']
        mounted=edges['pc.0000']['transitions'][0]
        self.assertEqual(mounted['to'],'pc.0004')
        self.assertTrue(all(effect['path'][0]=='vars' for effect in mounted['effects']))
        self.assertEqual(edges['pc.0004']['transitions'][0]['effects'],[])

    def test_title_raster_does_not_install_field_panorama_or_compass_commands(self):
        code=bytes.fromhex('fe52 fe80')+struct.pack('<7H',512,0,320,224,480,2,0)+bytes.fromhex('fe81000000002001e000')
        result=FieldEventCompiler(bundle(code)).compile()
        self.assertTrue(all(not edge['commands'] for node in result['catalog'][1]['nodes'].values() for edge in node['transitions']))
        field=FieldEventCompiler(bundle(code),field=1).compile()['flow']
        types=[command['type'] for node in field['nodes'].values() for edge in node['transitions'] for command in edge['commands']]
        self.assertEqual(types,['compass.visible','background.texture','background.anchor'])

    def test_title_camera_response_retains_source_progress_without_a_3d_camera(self):
        result=FieldEventCompiler(bundle(bytes.fromhex('9b 0180 0180 00'))).compile()
        edge=result['catalog'][1]['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[])
        self.assertEqual(edge['to'],'pc.0005')
        self.assertEqual(edge['effects'],[])

    def test_camera_response_binds_source_words_without_scratch_state(self):
        for code,expected in [(bytes.fromhex('9b 0080 0c80 00'),dict(type='camera.response',args=dict(target=1,eye=12,quantum=1/64,fraction_bits=16,invert_y=True),**{'await':False})),
                              (bytes.fromhex('9b 0004 0204 00'),dict(type='camera.response',args=dict(quantum=1/64,fraction_bits=16,invert_y=True),args_from=dict(target=['vars','1024'],eye=['vars','1026']),**{'await':False}))]:
            edge=FieldEventCompiler(bundle(code),field=1).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['effects'],[])
            self.assertEqual(edge['commands'],[expected])

    def test_entity_initialization_keeps_source_flags_without_dummy_controller_state(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('bc 99 00')), field=1).compile()['flow']
        initial = flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(initial['effects'], [dict(op='math', path=['entities', '0', bank], operator='bit_or', value=mask, bits=32, signed=False) for bank, mask in [('flags0', 0x100), ('flags4', 0x800)]])
        camera = flow['nodes']['pc.0001']['transitions'][0]
        # 8008fb98 snapshots the follow camera before it enters script mode.
        self.assertEqual(camera['effects'], [dict(op='copy',path=['presentation','camera','snapshot',name],value_path=['presentation','camera','follow',name]) for name in ('heading','pitch','distance')])
        self.assertEqual(camera['commands'], [dict(type='camera.response',args=dict(target=12,eye=12,quantum=1/64,fraction_bits=16,invert_y=True), **{'await':False}),dict(type='camera.script', args=dict(enabled=True), **{'await': False}),dict(type='camera.orbit_control',args=dict(enabled=False),**{'await':False})])

    def test_variable_rotation_binds_source_word_without_scratch_state(self):
        for opcode, axis, sign in ((0xbd,'x',-1),(0xbe, 'x', 1), (0xbf, 'y', 1), (0xc0, 'y', -1), (0xc1, 'z', -1), (0xc2, 'z', 1)):
            with self.subTest(opcode=opcode):
                flow = FieldEventCompiler(bundle(bytes((opcode, 0, 4, 0))), field=1).compile()['flow']
                edge = flow['nodes']['pc.0000']['transitions'][0]
                self.assertEqual(edge['effects'], [])
                self.assertEqual(edge['commands'], [dict(type='actor.rotate_by', args=dict(actor='0', axis=axis, radians_scale=sign * math.tau / 4096), args_from=dict(radians=['vars', '1024']))])

    def test_party_changes_use_canonical_membership_without_roster_rebuild(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('fe1802 c6 00 00')), field=15).compile()['flow']
        edges = flow['nodes']['pc.0000']['transitions']
        self.assertEqual(edges[0]['when'], {'any': [dict(path=['party'], op='contains', value=2), dict(path=['party'], op='size_gte', value=3)]})
        self.assertEqual(edges[0]['to'], 'pc.0005')
        self.assertEqual(edges[1]['to'], 'pc.0003')
        self.assertEqual(edges[1]['effects'][0], dict(op='array_add', path=['party'], value=2, unique=True, maximum_count=3))
        self.assertFalse(any(effect['op'] == 'roster' for edge in edges for effect in edge.get('effects', [])))
        for selected in (2, 0xfd, 0xfe, 0xff):
            flow = FieldEventCompiler(bundle(bytes([0xfe, 0x19, selected, 0])), field=15).compile()['flow']
            effect = flow['nodes']['pc.0000']['transitions'][0]['effects'][0]
            member = dict(value_path=['party', str(selected - 0xfd)]) if selected >= 0xfd else dict(value=selected)
            self.assertEqual(effect, dict(op='array_remove', path=['party'], **member))

    def test_native_execution_allowance_does_not_create_fake_scene_state(self):
        compiled = FieldEventCompiler(bundle(bytes.fromhex('c6 00')), field=1,slot=1).compile()['flow']
        edges = [edge for node in compiled['nodes'].values() for edge in node['transitions']]
        self.assertTrue(any(edge['source']['bytes'] == 'c6' for edge in edges))
        self.assertFalse(any(edge.get('effects') or edge.get('commands') for edge in edges))

    def test_title_menu_wait_does_not_depend_on_field_menu_flag(self):
        title = FieldEventCompiler(bundle(bytes.fromhex('fe57 fe87 00')), field=490).compile()
        nodes = title['catalog'][1]['nodes']
        self.assertEqual(nodes['pc.0002']['transitions'][0]['to'], 'pc.0004')
        self.assertNotIn('pc.0002.joining', nodes)
        self.assertNotIn('menu_open', title['world'])
        field = FieldEventCompiler(bundle(bytes.fromhex('fe55 fe87 00')), field=15).compile()
        nodes = field['flow']['nodes']
        self.assertEqual(nodes['pc.0002.joining']['transitions'][0]['when'], dict(path=['menu_open'], value=False))

    def test_explicit_battle_sentinel_resumes_its_script_after_combat(self):
        source=bytes.fromhex('fe84 0880 0080 ffff 0080 870180 00')
        nodes=FieldEventCompiler(bundle(source),field=22).compile()['flow']['nodes']
        edge=nodes['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='battle.play',args=dict(asset=8,resume=True),**{'await':True})])
        self.assertNotIn('end',edge)
        self.assertEqual(nodes[edge['to']]['transitions'][0]['to'],'pc.000a')
        self.assertEqual(nodes['pc.000a']['transitions'][0]['effects'][0],dict(op='set',path=['vars','0'],value=1))

    def test_battling_launch_carries_six_operands_and_resumes_behind_the_module_wait(self):
        # Field 221's first tournament bout: fe bf 0,0,0,5,3,1 then fe 7f.
        source=bytes.fromhex('febf 0080 0080 0080 0580 0380 0180 fe7f 870180 00')
        nodes=FieldEventCompiler(bundle(source),field=22).compile()['flow']['nodes']
        edge=nodes['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='battling.play',args=dict(launch=0,rule=0,player_gear=0,opponent_gear=5,rounds=3,level=1),**{'await':True})])
        self.assertNotIn('end',edge)
        self.assertEqual(nodes[edge['to']]['transitions'][0]['to'],'pc.000e')
        self.assertEqual(nodes['pc.000e']['transitions'][0]['commands'],[dict(type='wait',args=dict(ticks=1),**{'await':True})])
        # Field 222 binds both Gears and the level to variables 0x402/0x404/0x406.
        edge=FieldEventCompiler(bundle(bytes.fromhex('febf 0080 0080 0204 0404 0180 0604 fe7f 00')),field=22).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='battling.play',args=dict(launch=0,rule=0,rounds=1),
            args_from=dict(player_gear=['vars','1026'],opponent_gear=['vars','1028'],level=['vars','1030']),**{'await':True})])
        for unknown in ('febf 0380 0080 0080 0080 0080 0080 00','febf 0080 0380 0080 0080 0080 0080 00'):
            with self.assertRaisesRegex(ValueError,'unknown Battling launch kind or rule'):
                FieldEventCompiler(bundle(bytes.fromhex(unknown)),field=22).compile()

    def test_battling_result_is_copied_to_the_named_variable(self):
        nodes=FieldEventCompiler(bundle(bytes.fromhex('fec0 0404 00')),field=22).compile()['flow']['nodes']
        edge=nodes['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='copy',path=['vars','1028'],value_path=['battling','result'],bits=16,signed=True,rounding='floor')])
        self.assertEqual(edge['to'],'pc.0004')

    def test_explicit_battle_binds_a_variable_formation(self):
        # fe 84 with a clear bit 15 reads the formation from var[0x400].
        nodes=FieldEventCompiler(bundle(bytes.fromhex('fe84 0004 0380 ffff 0080 00')),field=22).compile()['flow']['nodes']
        edge=nodes['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='battle.play',args=dict(resume=True),args_from=dict(asset=['vars','1024']),**{'await':True})])
        self.assertNotIn('end',edge)
        leaving=FieldEventCompiler(bundle(bytes.fromhex('fe84 0004 0380 1680 0280 00')),field=22).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(leaving['commands'],[dict(type='battle.play',args=dict(return_field=22,entry=2),args_from=dict(asset=['vars','1024']),**{'await':True})])
        self.assertEqual(leaving['end'],'handoff')
        with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):
            FieldEventCompiler(bundle(bytes.fromhex('fe84 0880 0380 0004 0080 00')),field=22).compile()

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
            def initial_campaign_state(self):return dict(party=[0],party_frame_mask=65535,available_party=[0],character_stats={},assigned_gears={},gold=0,inventory={},inventory_slots={},ammunition_counters=[100]*96)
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

    def test_gold_commands_clamp_before_publishing_currency(self):
        for opcode,limit,value in ((0x8f,'maximum',9999999),(0x90,'minimum',0)):
            with self.subTest(opcode=opcode):
                flow=FieldEventCompiler(bundle(bytes((opcode,5,0x80,0))),field=5).compile()['flow']
                edge=flow['nodes']['pc.0000']['transitions'][0]
                self.assertEqual(edge['to'],'pc.0003')
                self.assertEqual(edge['effects'],[dict(op='math',path=['gold'],operator='add' if opcode==0x8f else 'sub',value=5,bits=32,signed=True,**{limit:value})])
                self.assertNotIn('pc.0000.clamp',flow['nodes'])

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
        self.assertEqual(edge['effects'],[])
        self.assertEqual(len(edge['commands']),3)
        for slot,command in enumerate(edge['commands']):
            self.assertEqual(command['type'],'party.move')
            self.assertTrue(command['await'])
            self.assertEqual(command['args']['slot'],slot)
            self.assertEqual(command['args']['coordinate_scale'],1/64)
        self.assertEqual(edge['commands'][0]['args']['x'],-64)
        self.assertEqual(edge['commands'][2]['args']['z'],-320)
        self.assertEqual(edge['commands'][1]['args']['angle'],255)

    def test_party_gather_uses_independently_owned_shared_travel_commands(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe2400')),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[])
        self.assertEqual(edge['commands'],[dict(type='party.move',args=dict(slot=slot,gather=True),**{'await':True}) for slot in (1,2)])

    def test_three_dimensional_move_does_not_snap_back_to_walkmesh(self):
        edge=FieldEventCompiler(bundle(bytes.fromhex('4c c0ff 8000 e0 4000 00')),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual([e['value'] for e in edge['effects']],[-1,2,-1])
        self.assertFalse(edge['commands'][0]['args']['follow_surface'])
        self.assertTrue(edge['commands'][0]['args']['has_height'])
        self.assertNotIn('max_ticks',edge['commands'][0]['args'])

    def test_field_word_operands_cannot_escape_the_original_two_kibibyte_bank(self):
        with self.assertRaisesRegex(ValueError,'outside the original word bank'):
            FieldEventCompiler(bundle(bytes.fromhex('20 0008 00')),field=1).compile()

    def test_music_tempo_uses_driver_256_scale_and_240_hz_ramp(self):
        command=FieldEventCompiler(bundle(bytes.fromhex('fe10 7080 b084 00')),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(scale=112/256,ticks=150))

    def test_signed_movie_range_retains_sector_and_absolute_frame_numbers(self):
        command=FieldEventCompiler(bundle(bytes.fromhex('fea0 0600 4826 d503 4704 0800 f8 00')),field=20).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args']['first_frame'],981)
        self.assertEqual(command['args']['frames'],1095)
        self.assertEqual(command['args']['sector_offset'],9800)
        self.assertFalse(command['args']['skippable'])

    def test_movie_cue_list_installs_the_sounds_80085678_plays(self):
        # fe a0's fifth value 8 names cue list 8 of 800ae060; 0xff names none.
        command=FieldEventCompiler(bundle(bytes.fromhex('fea0 0600 4826 d503 4704 0800 f8 00')),field=20).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args']['cue_list'],8);self.assertNotIn('mode',command['args'])
        command=FieldEventCompiler(bundle(bytes.fromhex('fea0 0600 4826 d503 4704 ff00 f8 00')),field=20).compile()['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertNotIn('cue_list',command['args'])
        from unittest.mock import patch
        from asset_pipeline.field_events import bind_movie_cues,MOVIE_CUE_VOLUME
        overlay=bytearray(0x800ae060-0x8006faf0)+struct.pack('<12H',0xffff,0,0,0,0xffff,0,1,0x0301,60,0x0404,0xffff,0)
        class Disc:
            def file(self,number):
                self.assertEqual(number,36) if False else None;return bytes(overlay)
        catalog=[dict(nodes=dict(a=dict(transitions=[dict(commands=[dict(type='movie.play',args=dict(cue_list=1))])])))]
        with patch('asset_pipeline.field_events.unpack',side_effect=lambda data:data):requests=bind_movie_cues(Disc(),catalog)
        args=catalog[0]['nodes']['a']['transitions'][0]['commands'][0]['args']
        self.assertEqual(args,dict(cues=[[1,'movie-cue-1.1',7],[60,'movie-cue-1.4',0]],cue_volume=MOVIE_CUE_VOLUME))
        self.assertEqual(requests,{('movie_sound',(1<<16)|1,'sound/movie-cue-1.1'),('movie_sound',(1<<16)|4,'sound/movie-cue-1.4')})

    def test_temporary_upload_release_and_debug_print_preserve_the_visible_actor(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe16 fe743e00 00')),field=16).compile()['flow']
        for key,target in (('pc.0000','pc.0002'),('pc.0002','pc.0006')):
            edge=flow['nodes'][key]['transitions'][0]
            self.assertEqual(edge.get('commands',[]),[])
            self.assertEqual(edge.get('effects',[]),[])
            self.assertEqual(edge['to'],target)
        with self.assertRaises(ValueError):FieldEventCompiler(bundle(bytes.fromhex('fe743e')),field=16).compile()

    def test_alternate_texture_upload_retains_decoded_drawing_and_next_instruction(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('fea6 0e80 0080 00')),field=65).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge.get('commands',[]),[]);self.assertEqual(edge.get('effects',[]),[]);self.assertEqual(edge['to'],'pc.0006')
        with self.assertRaises(ValueError):FieldEventCompiler(bundle(bytes.fromhex('fea6 0e80 00')),field=65).compile()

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
        self.assertEqual(clamp[1]['effects'][0],dict(op='math',path=['character_stats','2','hp'],operator='bit_and',value=65535,bits=32,signed=False))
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
        self.assertEqual(edge['commands'][0],dict(type='actor.move',args=dict(actor='0',follow_surface=False,has_height=True,max_ticks=30),args_from=dict(destination=['entities','0','destination']),**{'await':True}))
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
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[])
        self.assertEqual(edge['effects'][1]['value'],0xb0)
        self.assertTrue(all(effect['path']==['entities','0','flags0'] for effect in edge['effects']))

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

    def test_installed_variable_party_character_selects_prebound_original_banks(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('16 3e 00 00')),field=16,party=[0],sprite_bank_count=2).compile()['flow']
        present,absent=flow['nodes']['pc.0000']['transitions']
        self.assertEqual(present['when'],dict(path=['party'],op='contains',value_path=['vars','62']))
        self.assertEqual(present['to'],'pc.0000.character')
        self.assertNotIn('commands',present)
        self.assertEqual(absent['end'],'absent_party')
        choices=flow['nodes'][present['to']]['transitions']
        # The eleven roster characters and the field guest (identity 11).
        self.assertEqual(len(choices),12)
        for character,edge in enumerate(choices):
            self.assertEqual(edge['when'],dict(path=['vars','62'],value=character))
            self.assertEqual(edge['commands'],[dict(type='actor.character',args=dict(actor='0',asset=character))])

    def test_installed_dynamic_sprites_bind_each_original_bank_before_execution(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('0b 06 04 00')),field=5,sprite_bank_count=3).compile()['flow']
        checked=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(checked['effects'][0]['op'],'require')
        self.assertEqual(checked['effects'][0]['path'],['vars','1030'])
        self.assertEqual((checked['effects'][0]['minimum'],checked['effects'][0]['maximum']),(0,2))
        choices=flow['nodes'][checked['to']]['transitions']
        self.assertEqual([edge['when'] for edge in choices],[dict(path=['vars','1030'],value=bank) for bank in range(3)])
        self.assertEqual([edge['commands'][0]['args']['asset'] for edge in choices],[0,1,2])
        self.assertTrue(all('args_from' not in edge['commands'][0] and edge['to']=='pc.0003' for edge in choices))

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
        self.assertEqual(edge['effects'],[])
        self.assertEqual(edge['commands'][0]['args']['radians_scale'],-math.tau/4096)
        self.assertEqual(edge['commands'][0]['type'],'actor.model_rotation')
        self.assertEqual(edge['commands'][0]['args_from'],dict(radians=['vars','1032']))
        command=flow['nodes']['pc.0003']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(actor='0',axis='x',radians=-math.pi/2))

    def test_absolute_rotation_preserves_the_selected_source_axis(self):
        for axis,sign in ((0,-1),(1,1),(2,-1)):
            flow=FieldEventCompiler(bundle(bytes.fromhex('580084')+bytes((axis,0))),field=35).compile()['flow']
            command=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
            self.assertEqual(command['type'],'actor.rotation')
            self.assertEqual(command['args'],dict(actor='0',axis='xyz'[axis],radians=sign*math.pi/2))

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
        # 80090300 (AB) fills both the start and the end point of both tracks.
        self.assertEqual(writes,[dict(op='copy',path=['presentation','camera',component,role],scope='facts',value_path=[component]) for component in ('target','eye') for role in ('start','end')])
        for code,component in (('60','target'),('64','eye')):
            flow=FieldEventCompiler(bundle(bytes.fromhex(code+' 00')),field=14).compile()['flow']
            self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args'],dict(target=component=='target',position=component=='eye'))
            self.assertEqual(flow['nodes']['pc.0000.waiting']['transitions'][0]['effects'],[dict(op='copy',path=['presentation','camera',component,'start'],scope='facts',value_path=[component])])
    def test_camera_orbit_uses_the_same_eye_target_basis_as_geometry(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('b5 01 80 0a 80 00')),field=14).compile()['flow']
        command=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(command['args'],dict(sector=5,ticks=10))

    def test_2d_placement_resets_height_using_the_active_walkmesh(self):
        flow=FieldEventCompiler(bundle(bytes.fromhex('19 40 00 80 ff c0 00')),field=2).compile()['flow']
        commands=flow['nodes']['pc.0000']['transitions'][0]['commands']
        self.assertEqual([command['type'] for command in commands],['actor.position','actor.ground'])
        self.assertEqual(commands[1]['args'],dict(actor='0',source_search=True))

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
        completion = flow['nodes']['pc.0000.waiting']['transitions'][0]
        branches = flow['nodes'][completion['to']]['transitions']
        self.assertEqual([edge['to'] for edge in branches],['pc.0005','pc.0006'])

    def test_parked_invocation_does_not_end_or_publish_frame_timers(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('5b ff')),field=4).compile()['flow']
        edge = flow['nodes']['pc.0000']['transitions'][0]
        self.assertNotIn('end',edge)
        self.assertEqual(edge['commands'],[dict(type='actor.stop',args=dict(actor='0'))])
        self.assertEqual(flow['nodes'][edge['to']]['transitions'],[])
        self.assertEqual(edge['effects'],[dict(op='set',path=['entities','0','initialized'],value=True),dict(op='add',path=['initialized_count'],value=1)])
        self.assertNotIn('on_end',flow)

    def test_gear_damage_selects_the_live_slot_and_never_destroys_the_gear(self):
        # fe ac: Gear HP of party slot 0's member -= 15, floored at 1.
        nodes=FieldEventCompiler(bundle(bytes.fromhex('fe ac 0f00 81 00')),field=17,party=[0]).compile()['flow']['nodes']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['to'],'pc.0000.gear_hp.0')
        edge=nodes['pc.0000.gear_hp.2']['transitions'][0];path=['character_stats','2','gear_hp']
        self.assertEqual(edge['when'],{'all':[dict(path=['party','0'],value=2),dict(path=['assigned_gears','2'],op='gte',value=0),dict(path=['assigned_gears','2'],op='ne',value=255)]})
        self.assertEqual(edge['effects'],[dict(op='math',path=path,operator='sub',bits=32,signed=True,value=15)])
        self.assertEqual(nodes['pc.0000.gear_hp.2']['transitions'][1],dict(automatic=True,to='pc.0000.gear_hp.3'))
        clamp=nodes['pc.0000.gear_hp.2.clamp']['transitions']
        self.assertEqual(clamp[0],dict(automatic=True,when=dict(path=path,op='lte',value=0),effects=[dict(op='set',path=path,value=1)],to='pc.0000.gear_hp.3'))
        self.assertEqual(clamp[1],dict(automatic=True,to='pc.0000.gear_hp.3'))
        self.assertEqual(nodes['pc.0000.gear_hp.10.clamp']['transitions'][1]['to'],'pc.0005')
        everyone=FieldEventCompiler(bundle(bytes.fromhex('fe ac 0604 00 00')),field=17,party=[0]).compile()['flow']['nodes']['pc.0000.gear_hp.0']['transitions'][0]
        self.assertEqual(everyone['when']['all'][0],dict(path=['party'],op='contains',value=0))
        self.assertEqual(everyone['effects'][0]['value_path'],['vars','1030'])

    def test_gear_command_flags_are_ored_into_the_character_record(self):
        # fe de: character 4's Gear command flags |= 0x4000 (or a variable).
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe de 0480 00c0 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'],[dict(op='math',path=['character_stats','4','gear_command_flags'],operator='bit_or',bits=16,signed=False,value=0x4000)])
        self.assertEqual(edge['to'],'pc.0006')
        bound=FieldEventCompiler(bundle(bytes.fromhex('fe de 0380 0004 00')),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(bound['effects'][0]['value_path'],['vars','1024'])
        with self.assertRaisesRegex(ValueError,'outside the character records'):
            FieldEventCompiler(bundle(bytes.fromhex('fe de 0b80 00c0 00')),field=17).compile()

    def test_mecha_node_pool_budget_and_empty_handler_have_no_runtime_effect(self):
        # fe ce only sizes a retail allocation pool; fe d2 only skips its operand.
        for code,following in (('fe ce 6480 00','pc.0004'),('fe d2 0480 00','pc.0004')):
            edge=FieldEventCompiler(bundle(bytes.fromhex(code)),field=17).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual((edge['effects'],edge['commands'],edge['to']),([],[],following))
        with self.assertRaisesRegex(ValueError,'reduced mecha node pool'):
            FieldEventCompiler(bundle(bytes.fromhex('fe ce 2080 00')),field=17).compile()
        with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):
            FieldEventCompiler(bundle(bytes.fromhex('fe ce 0004 00')),field=17).compile()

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
            FieldEventCompiler(bundle(b'\0'), field=489)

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

    def test_dialogue_number_controls_bind_the_window_registers_read_at_open(self):
        from asset_pipeline.text import messages
        message=messages(struct.pack('<IHBB',0,8,24,4)+bytes((15,10,1,32,15,12,0,0)))[0]
        flow = FieldEventCompiler(bundle(bytes.fromhex('d2 00 00 01 00')), field=4, dialogs=[message]).compile()
        opened = flow['flow']['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(opened['args_from']['number0'],['vars','22'])
        self.assertEqual(opened['args_from']['number1'],['vars','24'])
        self.assertNotIn('number2',opened['args_from'])
        self.assertIn('22',flow['variables']);self.assertIn('24',flow['variables'])

    def test_polling_cycle_yields_without_delaying_an_acyclic_jump(self):
        loop = FieldEventCompiler(bundle(bytes.fromhex('01 00 00')), field=4).compile()['flow']
        edge = loop['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'], [dict(type='wait', args=dict(ticks=1), **{'await':True})])
        barrier = loop['nodes'][edge['to']]['transitions'][0]
        self.assertEqual(barrier['action'], 'event.complete')
        self.assertEqual(barrier['to'], 'pc.0000')
        straight = FieldEventCompiler(bundle(bytes.fromhex('01 03 00 00')), field=4).compile()['flow']
        self.assertEqual(straight['nodes']['pc.0000']['transitions'][0]['commands'], [])

    def test_synchronous_camera_receipts_cannot_hide_a_busy_cycle(self):
        loop=FieldEventCompiler(bundle(bytes.fromhex('60 64 01 0000')),field=27).compile()['flow']
        self.assertEqual(loop['nodes']['pc.0002']['transitions'][0]['commands'],[dict(type='wait',args=dict(ticks=1),**{'await':True})])
        timed=FieldEventCompiler(bundle(bytes.fromhex('26 0180 01 0000')),field=27).compile()['flow']
        self.assertFalse(any('.yield.' in name for name in timed['nodes']))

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

    def test_variable_party_join_places_or_marks_available_and_skips_the_load(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('fe c6 42 04 fe 1a 00')),field=4).compile()['flow']
        edges = flow['nodes']['pc.0000']['transitions']
        self.assertEqual(len(edges),25)
        self.assertEqual((edges[0]['when'],edges[0]['to']),(dict(path=['vars','1090'],value=255),'pc.0006'))
        self.assertNotIn('effects',edges[0])
        kept,placed = edges[7],edges[8]
        self.assertEqual(kept['when'],{'all':[dict(path=['vars','1090'],value=3),{'any':[dict(path=['party'],op='contains',value=3),dict(path=['party'],op='size_gte',value=3)]}]})
        self.assertEqual((kept['to'],kept['effects'][0]),('pc.0006',dict(op='array_add',path=['available_party'],value=3,unique=True)))
        self.assertEqual((placed['when'],placed['to']),(dict(path=['vars','1090'],value=3),'pc.0004'))
        self.assertEqual(placed['effects'][:2],[dict(op='array_add',path=['party'],value=3,unique=True,maximum_count=3),dict(op='array_add',path=['available_party'],value=3,unique=True)])
        self.assertIn(dict(op='copy',path=['vars','64'],value_path=['party'],index_path=['entities','0','party_slot_index'],default=255),placed['effects'])
        self.assertIn('pc.0004',flow['nodes']);self.assertIn('pc.0006',flow['nodes'])
        literal = FieldEventCompiler(bundle(bytes.fromhex('fe c6 03 80 fe 1a 00')),field=4).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual([edge['to'] for edge in literal],['pc.0006','pc.0004'])
        self.assertEqual(literal[1]['effects'][0],dict(op='array_add',path=['party'],value=3,unique=True,maximum_count=3))
        nobody = FieldEventCompiler(bundle(bytes.fromhex('fe c6 ff 80 fe 1a 00')),field=4).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual([(edge['to'],'effects' in edge) for edge in nobody],[('pc.0006',False)])
        # Identity 11, the field guest, takes a slot like a roster character.
        guest = FieldEventCompiler(bundle(bytes.fromhex('fe c6 0b 80 fe 1a 00')),field=4).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual([edge['to'] for edge in guest],['pc.0006','pc.0004'])
        self.assertEqual(guest[1]['effects'][:2],[dict(op='array_add',path=['party'],value=11,unique=True,maximum_count=3),dict(op='array_add',path=['available_party'],value=11,unique=True)])
        self.assertEqual((edges[23]['when'],edges[24]['when']),({'all':[dict(path=['vars','1090'],value=11),{'any':[dict(path=['party'],op='contains',value=11),dict(path=['party'],op='size_gte',value=3)]}]},dict(path=['vars','1090'],value=11)))
        with self.assertRaisesRegex(ValueError,'Invalid staged party character'):
            FieldEventCompiler(bundle(bytes.fromhex('fe c6 0c 80 fe 1a 00')),field=4).compile()

    def test_availability_branch_tests_the_roster_availability_set(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('b9 09 05 00 00 00')),field=4).compile()['flow']
        available,unavailable = flow['nodes']['pc.0000']['transitions']
        self.assertEqual((available['when'],available['to']),(dict(path=['available_party'],op='contains',value=9),'pc.0004'))
        self.assertEqual((unavailable['when'],unavailable['to']),({},'pc.0005'))
        # Bit 11 is the field guest's recruited bit; no identity owns bit 12.
        guest = FieldEventCompiler(bundle(bytes.fromhex('b9 0b 05 00 00 00')),field=4).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(guest['when'],dict(path=['available_party'],op='contains',value=11))
        with self.assertRaisesRegex(ValueError,'availability bit'):
            FieldEventCompiler(bundle(bytes.fromhex('b9 0c 05 00 00 00')),field=4).compile()

    def test_out_of_table_party_identities_always_take_the_absent_path(self):
        for code in ('16 0e 80 00','16 fc 80 00','fe 21 0e 80 00'):
            flow = FieldEventCompiler(bundle(bytes.fromhex(code)),field=69).compile()['flow']
            edges = flow['nodes']['pc.0000']['transitions']
            self.assertEqual(len(edges),1)
            self.assertEqual(edges[0]['end'],'absent_party')
            self.assertNotIn('when',edges[0])

    def test_field_guest_actor_and_join_use_party_membership_without_a_character_record(self):
        # 16 0b: Margie's actor is present while a party slot holds identity 11 (0x8009fa00) and binds her drawing.
        present,absent = FieldEventCompiler(bundle(bytes.fromhex('16 0b 80 00')),field=69).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual(present['when'],dict(path=['party'],op='contains',value=11))
        self.assertEqual(present['commands'],[dict(type='actor.character',args=dict(actor='0',asset=11))])
        self.assertEqual((absent['end'],absent['commands']),('absent_party',[dict(type='actor.visible',args=dict(actor='0',visible=False))]))
        # fe 18 0b in an initializer: a free slot takes her, a full party only records the recruited bit.
        compiled = FieldEventCompiler(bundle(bytes.fromhex('fe 18 0b fe 1a 00')),field=69).compile()
        kept,placed = compiled['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual(kept['when'],{'any':[dict(path=['party'],op='contains',value=11),dict(path=['party'],op='size_gte',value=3)]})
        self.assertEqual((kept['to'],kept['effects'][0]),('pc.0005',dict(op='array_add',path=['available_party'],value=11,unique=True)))
        self.assertEqual((placed['to'],placed['effects'][:3]),('pc.0003',[dict(op='array_add',path=['party'],value=11,unique=True,maximum_count=3),dict(op='array_add',path=['available_party'],value=11,unique=True),dict(op='set',path=['party_load','character'],value=11)]))
        # Her slot is published to the party-slot words like any other identity.
        self.assertIn(dict(op='copy',path=['vars','66'],value_path=['party'],index_path=['entities','0','party_slot_index'],default=255),placed['effects'])
        # No effect or command of either instruction names a character record.
        self.assertNotIn('character_stats',json.dumps(compiled['flow']))
        # fe 19 0b empties her slot; ba/bb 0b set and clear recruited bit 11.
        left = FieldEventCompiler(bundle(bytes.fromhex('fe 19 0b 00')),field=69).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(left['effects'][0],dict(op='array_remove',path=['party'],value=11))
        for code,effect in (('ba 0b 00',dict(op='array_add',path=['available_party'],value=11,unique=True)),('bb 0b 00',dict(op='array_remove',path=['available_party'],value=11))):
            self.assertEqual(FieldEventCompiler(bundle(bytes.fromhex(code)),field=69).compile()['flow']['nodes']['pc.0000']['transitions'][0]['effects'],[effect])
        # fe 3b 0b: her actors clear bit 11 of the 16-bit frame word, which no reader keeps.
        frame = FieldEventCompiler(bundle(bytes.fromhex('fe 3b 0b 80 00')),field=69).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(frame['effects'],[dict(op='math',path=['party_frame_mask'],operator='clear_bit',value=11,bits=16,signed=False)])
        with self.assertRaisesRegex(ValueError,'Invalid party-frame character selector'):
            FieldEventCompiler(bundle(bytes.fromhex('fe 3b 0c 80 00')),field=69).compile()
        # Identities above 11 have no drawing, slot owner or recruited bit.
        for code,message in (('fe 18 0c fe 1a 00','Invalid staged party character'),('bb 0c 00','availability bit')):
            with self.assertRaisesRegex(ValueError,message):
                FieldEventCompiler(bundle(bytes.fromhex(code)),field=69).compile()

    def test_field_guest_joining_after_initialization_reinitializes_her_actor(self):
        # Actor 0 changes the party in script 2; actor 1's initializer starts 16 0b.
        header=bytearray(0x84+2*0x40);struct.pack_into('<I',header,0x80,2)
        code=bytes.fromhex('00')+bytes.fromhex('fe 18 0b fe 1a 00')+bytes.fromhex('16 0b 80 00')
        struct.pack_into('<3H',header,0x84,0,0,1);struct.pack_into('<H',header,0x84+0x40,7)
        flow = FieldEventCompiler(bytes(header)+code,field=69,actor=0,slot=2).compile()['flow']
        kept,placed = flow['nodes']['pc.0001']['transitions']
        self.assertEqual(kept['to'],'pc.0006')
        self.assertNotIn(dict(op='set',path=['party_load','character'],value=11),placed['effects'])
        load = flow['nodes'][placed['to']]['transitions']
        self.assertEqual([command for edge in load for command in edge.get('commands',[])],[dict(type='actor.reinitialize',args=dict(actor='1',leader=True),**{'await':False})])
        joining = flow['nodes'][flow['nodes'][load[0]['to']]['transitions'][0]['to']]['transitions'][0]
        self.assertEqual((joining['when'],joining['commands'],joining['to']),(dict(path=['entities','1','initialized'],value=True),[dict(type='party.regroup',args={},**{'await':False})],'pc.0006'))

    def test_actor_state_and_position_queries_resolve_follower_party_slots(self):
        for opcode,enabled in ((0x27,False),(0x28,True),(0x29,False)):
            for operand,slot in ((0xfe,'1'),(0xfd,'2')):
                edges = FieldEventCompiler(bundle(bytes((opcode,operand,0))),field=69).compile()['flow']['nodes']['pc.0000']['transitions']
                self.assertEqual(edges[0]['when'],dict(path=['party_actors',slot],value=0))
                self.assertEqual(edges[0]['effects'],[dict(op='set',path=['entities','0','enabled'],value=enabled)])
                self.assertEqual(edges[0].get('commands'),[dict(type='actor.visible',args=dict(actor='0',visible=False),**{'await':False})] if opcode==0x29 else None)
                self.assertEqual(edges[-1],dict(automatic=True,to='pc.0002'))
        for operand,slot in ((0xfe,'1'),(0xfd,'2')):
            edges = FieldEventCompiler(bundle(bytes((0x2d,operand,0x18,0x05,0x1a,0x05,0x28,0x05,0))),field=69).compile()['flow']['nodes']['pc.0000']['transitions']
            self.assertEqual(edges[0]['when'],dict(path=['party_actors',slot],value=0))
            self.assertEqual(edges[0]['effects'],[dict(op='copy',path=['vars',str(variable)],value_path=['entities','0','position',axis],scale=scale) for variable,axis,scale in ((0x518,'x',64),(0x51a,'z',64),(0x528,'y',-64))])
            self.assertEqual(edges[-1],dict(automatic=True,to='pc.0008'))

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

    def test_model_swivel_about_the_vertical_axis_keeps_the_source_sign(self):
        # d8: +0x12c mode 2 selects the rotation vector (0,angle,0).
        flow=FieldEventCompiler(bundle(bytes.fromhex('d8 00 88 d8 26 04 00')),field=14).compile()['flow']
        literal=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(literal,dict(type='actor.model_rotation',args=dict(actor='0',axis='y',radians=math.pi),**{'await':False}))
        bound=flow['nodes']['pc.0003']['transitions'][0]['commands'][0]
        self.assertEqual(bound['args'],dict(actor='0',axis='y',radians_scale=math.tau/4096))
        self.assertEqual(bound['args_from'],dict(radians=['vars','1062']))

    def test_camera_relative_facing_resolves_the_selected_actor(self):
        # 68: selector ff/fe/fd are the party slots' actors; fb is the caller.
        flow=FieldEventCompiler(bundle(bytes.fromhex('68 fe 06 80 68 fb 01 80 00')),field=14).compile()['flow']
        dispatch=flow['nodes']['pc.0000']['transitions']
        self.assertEqual(dispatch[0]['when'],dict(path=['party_actors','1'],value=0))
        self.assertEqual(dispatch[0]['commands'],[dict(type='actor.face',args=dict(actor='0',angle=2,relative_camera=True),**{'await':False})])
        self.assertEqual(dispatch[-1],dict(automatic=True,to='pc.0004'))
        own=flow['nodes']['pc.0004']['transitions'][0]
        self.assertEqual(own['commands'],[dict(type='actor.face',args=dict(actor='0',angle=5,relative_camera=True),**{'await':False})])
        self.assertEqual(own['to'],'pc.0008')
        for source in ('68 fb 00 04 00','68 fb 10 80 00','68 05 01 80 00'):
            with self.assertRaises(ValueError):FieldEventCompiler(bundle(bytes.fromhex(source)),field=14).compile()

    def test_bounded_random_draw_reads_a_variable_limit_after_the_draw(self):
        # a8: var[0x49c] = (rand() * (var[0x448]+1)) >> 15.
        flow=FieldEventCompiler(bundle(bytes.fromhex('a8 9c 04 48 04 a8 9c 04 05 80 00')),field=14).compile()['flow']
        draw,span=['entities','0','query_coordinate'],['entities','0','query_target_coordinate']
        effects=flow['nodes']['pc.0000']['transitions'][0]['effects']
        self.assertEqual(effects[:4],[
            dict(op='random',path=draw,maximum=32767,seed_path=['random_seed']),
            dict(op='copy',path=span,value_path=['vars','1096'],offset=1),
            dict(op='math',path=draw,operator='mul',value_path=span,bits=32,signed=True),
            dict(op='math',path=draw,operator='shift_right',value=15,bits=32,signed=True)])
        self.assertEqual({name:effects[4][name] for name in ('op','path','value_path','bits')},dict(op='copy',path=['vars','1180'],value_path=draw,bits=16))
        self.assertEqual(flow['nodes']['pc.0005']['transitions'][0]['effects'],[dict(op='random',path=['vars','1180'],maximum=5,seed_path=['random_seed'])])

    def test_exit_approach_binds_variable_destinations(self):
        # 47 (80092ea0 -> 80092894): field@2 and entry@4 through 800acdec.
        edge=FieldEventCompiler(bundle(bytes.fromhex('47 00 0804 0a04')),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='field.exit',args=dict(actor='0'),args_from=dict(field=['vars','1032'],entry=['vars','1034']),**{'await':True})])
        edge=FieldEventCompiler(bundle(bytes.fromhex('47 00 0580 0280')),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='field.exit',args=dict(actor='0',field=5,entry=2),**{'await':True})])

    def test_movie_sector_offset_is_unsigned(self):
        # fe a0: 800a7290 reads 800c3a2a with lhu.
        edge=FieldEventCompiler(bundle(bytes.fromhex('fea0 0600 a08c 110e 9411 0000 f8 00')),field=15).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0]['args']['sector_offset'],36000)

    def test_dialogue_index_past_the_table_follows_the_retail_read(self):
        # 80033728 has no bounds check: index 1 of a one-message block reads
        # its offset from the size pair. Outside the block it stays rejected.
        from asset_pipeline.text import messages
        block=struct.pack('<IH2B',0,8,9,0)+bytes((32,33,0))
        self.assertEqual(messages(block,overflow=1)['text'],'B')
        self.assertEqual(messages(block,overflow=1)['dimensions'],dict(width=32,height=33))
        flow=FieldEventCompiler(bundle(bytes.fromhex('d2 0100 00 00')),field=15,dialogs=messages(block),dialog_block=block).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args']['message']['text'],'B')
        far=struct.pack('<IH2B',0,8,200,0)+bytes((32,33,0))
        with self.assertRaisesRegex(ValueError,'outside the message block'):messages(far,overflow=1)
        with self.assertRaisesRegex(ValueError,'Missing dialogue 1'):FieldEventCompiler(bundle(bytes.fromhex('d2 0100 00 00')),field=15,dialogs=messages(block)).compile()

    def test_field_changes_bind_variable_destinations(self):
        # 98/12 read every operand through the literal-or-variable reader.
        flow=FieldEventCompiler(bundle(bytes.fromhex('98 02 04 01 80')),field=14).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='field.change',args=dict(entry=1),args_from=dict(field=['vars','1026']),**{'await':True})])
        self.assertEqual(edge['end'],'handoff')
        flow=FieldEventCompiler(bundle(bytes.fromhex('98 3f c1 02 80')),field=14).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'],[dict(type='field.change',args=dict(field=0x413f,entry=2),**{'await':True})])
        flow=FieldEventCompiler(bundle(bytes.fromhex('12 04 00 03 80 00 80 1e 80')),field=14).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='field.change',args=dict(entry=3,mode=0,ticks=30),args_from=dict(field=['vars','4']),**{'await':True})])
        self.assertEqual(edge['end'],'handoff')
        flow=FieldEventCompiler(bundle(bytes.fromhex('12 0e 80 03 80 10 04 12 04')),field=14).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'][0]['args_from'],dict(mode=['vars','1040'],ticks=['vars','1042']))

    def test_axis_scale_binds_variable_axes_and_keeps_literal_ones(self):
        # fe 08 (8008d180): x literal 0x800, y from var 0x40e, z literal 0x1000.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe08 0088 0e04 0090 00')),field=14).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0];command=edge['commands'][0]
        self.assertEqual(command['type'],'actor.scale')
        self.assertEqual(command['args']['axes'],[0.5,1.0,1.0])
        self.assertEqual(list(command['args_from']),['scale_y'])
        copy=next(effect for effect in edge['effects'] if effect.get('path')==command['args_from']['scale_y'])
        self.assertEqual((copy['value_path'],copy['scale']),(['vars','1038'],1/4096))
        self.assertEqual(edge['to'],'pc.0008')

    def test_story_progress_copies_into_a_variable(self):
        # 88: var[0x40e] = var[0].
        flow=FieldEventCompiler(bundle(bytes.fromhex('88 0e 04 00')),field=14).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual({name:edge['effects'][0][name] for name in ('op','path','value_path')},dict(op='copy',path=['vars','1038'],value_path=['vars','0']))
        self.assertEqual(edge['to'],'pc.0003')

    def test_entity_character_query_follows_the_party_slot_registration(self):
        # 2f: var[0x470] = the running entity's character, or 0xff.
        flow=FieldEventCompiler(bundle(bytes.fromhex('2f 70 04 00')),field=14).compile()['flow']
        edges=flow['nodes']['pc.0000']['transitions']
        for slot in range(3):
            self.assertEqual(edges[slot]['when'],dict(path=['party_actors',str(slot)],value=0))
            self.assertEqual({name:edges[slot]['effects'][0][name] for name in ('op','path','value_path')},dict(op='copy',path=['vars','1136'],value_path=['party',str(slot)]))
            self.assertEqual(edges[slot]['to'],'pc.0003')
        self.assertEqual(edges[3],dict(automatic=True,effects=[dict(op='set',path=['vars','1136'],value=0xff)],to='pc.0003'))

    def test_heading_walk_binds_a_variable_duration(self):
        # 44: both the heading@1 and the duration@3 may be variables.
        flow=FieldEventCompiler(bundle(bytes.fromhex('44 40 05 42 05 44 00 84 10 80 44 00 84 42 05 00')),field=14).compile()['flow']
        both=flow['nodes']['pc.0000']['transitions'][0]['commands'][0]
        self.assertEqual(both,dict(type='actor.walk_heading',args=dict(actor='0',angle_scale=math.tau/4096,heading_offset=math.pi/2),args_from=dict(ticks=['vars','1346'],radians=['vars','1344']),**{'await':True}))
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['to'],'pc.0000.waiting')
        literal=flow['nodes']['pc.0005']['transitions'][0]['commands'][0]
        self.assertEqual(literal,dict(type='actor.walk_heading',args=dict(actor='0',ticks=16,radians=math.pi),**{'await':True}))
        timed=flow['nodes']['pc.000a']['transitions'][0]['commands'][0]
        self.assertEqual((timed['args'],timed['args_from']),(dict(actor='0',radians=math.pi),dict(ticks=['vars','1346'])))

    def test_exact_pad_branch_compares_the_whole_held_word(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('e2 00 30 07 00 00 00 00')),field=4).compile()['flow']
        edges = flow['nodes']['pc.0000']['transitions']
        self.assertEqual((edges[0]['when'],edges[0]['to']),(dict(path=['input','buttons'],value=0x3000),'pc.0005'))
        self.assertEqual((edges[1]['when'],edges[1]['to']),({},'pc.0007'))

    def test_camera_sector_query_uses_the_measured_orbit_heading(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('a5 00 04 00')),field=4).compile()['flow']
        edge = flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='camera.measure_orbit',args={},**{'await':True})])
        effects = flow['nodes']['pc.0000.waiting']['transitions'][0]['effects']
        self.assertEqual(effects[0],dict(op='copy',path=['vars','1024'],scope='facts',value_path=['heading'],scale=4096/math.tau,offset=0x8ff,rounding='floor',bits=16,signed=True))
        self.assertEqual([(effect['operator'],effect['value']) for effect in effects[1:]],[('shift_right',9),('bit_and',7)])
        # B5 turns the camera to engine sector (s+4)%8; the query returns s.
        for sector in range(8):
            for heading in ((sector+4)%8*512-255,(sector+4)%8*512,(sector+4)%8*512+256):
                self.assertEqual(((heading%4096+0x8ff)>>9)&7,sector)
                tangent=-(heading%4096)-0x800
                self.assertEqual((7-((tangent-0x100)>>9))&7,sector)

    def test_ether_recovery_selects_the_live_slot_and_caps_at_the_maximum(self):
        for opcode in ('7c','7e'):
            nodes=FieldEventCompiler(bundle(bytes.fromhex(opcode+'64008100')),field=17,party=[0]).compile()['flow']['nodes']
            edge=nodes['pc.0000.ep.2']['transitions'][0]
            self.assertEqual(edge['when'],dict(path=['party','0'],value=2))
            self.assertEqual(edge['effects'],[dict(op='math',path=['character_stats','2','ep'],operator='add',bits=16,signed=False,value=100)])
            cap=nodes['pc.0000.ep.2.cap']['transitions']
            self.assertEqual(cap[0]['when'],dict(path=['character_stats','2','ep'],op='gt',value_path=['character_stats','2','max_ep']))
            self.assertEqual(cap[0]['effects'],[dict(op='copy',path=['character_stats','2','ep'],value_path=['character_stats','2','max_ep'])])
            self.assertEqual((cap[1].get('effects'),cap[1]['to']),(None,'pc.0000.ep.3'))
            self.assertEqual(nodes['pc.0000.ep.10']['transitions'][1]['to'],'pc.0004')
            variable=FieldEventCompiler(bundle(bytes.fromhex(opcode+'06040000')),field=17,party=[0]).compile()['flow']['nodes']['pc.0000.ep.0']['transitions'][0]
            self.assertEqual(variable['when'],dict(path=['party'],op='contains',value=0))
            self.assertEqual(variable['effects'][0]['value_path'],['vars','1030'])

    def test_compass_restore_is_the_inverse_of_compass_hide(self):
        flow = FieldEventCompiler(bundle(bytes.fromhex('fe 51 fe 52 00')),field=4).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'],[dict(type='compass.visible',args=dict(enabled=True),**{'await':False})])
        self.assertEqual(flow['nodes']['pc.0002']['transitions'][0]['commands'],[dict(type='compass.visible',args=dict(enabled=False),**{'await':False})])

    def test_menu_button_gate_is_typed_field_state(self):
        # 80093bb0 (fe 4f) clears and 80093bd4 (fe 50) sets 800b21d0.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe50 fe4f 00')),field=4).compile()['flow']
        disable,enable=(flow['nodes'][name]['transitions'][0] for name in ('pc.0000','pc.0002'))
        self.assertEqual(disable['effects'],[dict(op='set',path=['menu_disabled'],value=True)])
        self.assertEqual(enable['effects'],[dict(op='set',path=['menu_disabled'],value=False)])
        self.assertEqual((disable['commands'],enable['commands'],disable['source']['bytes'],enable['to']),([],[],'fe50','pc.0004'))

    def test_control_release_and_seizure_also_write_the_menu_and_compass_bytes(self):
        # 80093ac8 (fe 53) clears and 80093b10 (fe 54) sets both 800b21d0 and 800b21d1.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe54 fe53 00')),field=4).compile()['flow']
        seize,release=(flow['nodes'][name]['transitions'][0] for name in ('pc.0000','pc.0002'))
        self.assertIn(dict(op='set',path=['menu_disabled'],value=True),seize['effects'])
        self.assertIn(dict(op='set',path=['menu_disabled'],value=False),release['effects'])
        self.assertEqual([(command['type'],command['args']) for command in seize['commands']],[('control.enabled',dict(enabled=False)),('compass.visible',dict(enabled=False))])
        self.assertEqual([(command['type'],command['args']) for command in release['commands']],[('control.enabled',dict(enabled=True)),('compass.visible',dict(enabled=True))])

    def test_party_organisation_stores_its_entry_and_awaits_the_screen(self):
        # 80093930: operand@2 -> variable 2 and its saved copies, menu request 1.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe560380 fe87 00')),field=71).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='party.organize',args={},**{'await':True})])
        self.assertEqual(edge['effects'],[dict(op='set',path=['vars','2'],value=3),dict(op='set',path=['saved_entry'],value=3),dict(op='set',path=['menu_open'],value=True)])
        self.assertEqual(edge['source']['bytes'],'fe560380')
        waiting=flow['nodes'][edge['to']]['transitions'][0]
        self.assertEqual((waiting['action'],waiting['to'],waiting['effects']),('event.complete','pc.0004',[dict(op='set',path=['menu_open'],value=False)]))
        variable=FieldEventCompiler(bundle(bytes.fromhex('fe560404 00')),field=71).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual([effect['op'] for effect in variable['effects'][:2]],['copy','copy'])
        self.assertEqual([(effect['path'],effect['value_path']) for effect in variable['effects'][:2]],[(['vars','2'],['vars','1028']),(['saved_entry'],['vars','1028'])])

    def test_party_organisation_before_a_field_change_orders_both_invocations(self):
        # 80093888: field@2, entry@4 as opcode 98, then the same menu request 1.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fecf 2581 0280 00')),field=71).compile()['flow']
        organize=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(organize['commands'],[dict(type='party.organize',args={},**{'await':True})])
        self.assertEqual((organize['to'],organize['source']['bytes']),('pc.0000.organize','fecf25810280'))
        returned=flow['nodes']['pc.0000.organize']['transitions'][0]
        self.assertEqual((returned['action'],returned['to'],returned['effects']),('event.complete','pc.0000.change',[dict(op='set',path=['menu_open'],value=False)]))
        change=flow['nodes']['pc.0000.change']['transitions'][0]
        self.assertEqual(change['commands'],[dict(type='field.change',args=dict(field=0x125,entry=2),**{'await':True})])
        self.assertEqual(change['end'],'handoff')
        self.assertNotIn('pc.0006',flow['nodes'])
        bound=FieldEventCompiler(bundle(bytes.fromhex('fecf 0404 0280 00')),field=71).compile()['flow']['nodes']['pc.0000.change']['transitions'][0]['commands'][0]
        self.assertEqual((bound['args'],bound['args_from']),(dict(entry=2),dict(field=['vars','1028'])))

    def test_name_entry_awaits_its_installed_name_slot(self):
        # 80093824: operand@2 -> 80059171, menu request 3.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe580780 fe581380 00')),field=71).compile()['flow']
        chuchu,gear=(flow['nodes'][name]['transitions'][0] for name in ('pc.0000','pc.0004'))
        self.assertEqual(chuchu['commands'],[dict(type='name.entry',args=dict(index=7),**{'await':True})])
        self.assertEqual(gear['commands'],[dict(type='name.entry',args=dict(index=0x13),**{'await':True})])
        self.assertIn(dict(op='set',path=['menu_open'],value=True),chuchu['effects'])
        self.assertEqual(flow['nodes'][chuchu['to']]['transitions'][0]['effects'],[dict(op='set',path=['menu_open'],value=False)])
        with self.assertRaisesRegex(ValueError,'Invalid original name slot'):FieldEventCompiler(bundle(bytes.fromhex('fe581f80 00')),field=71).compile()
        with self.assertRaisesRegex(ValueError,'variable command operand'):FieldEventCompiler(bundle(bytes.fromhex('fe580404 00')),field=71).compile()

    def test_save_prompt_awaits_the_save_point_menu_behind_its_two_questions(self):
        # 80093790: 80059171 = 1, menu request 6 -> 801c57a4 (texts 0x7d and 0x80).
        flow=FieldEventCompiler(bundle(bytes.fromhex('feda fe87 00')),field=71).compile()['flow']
        edge=flow['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='game.menu',args=dict(mode=1,save_prompt=dict(question=0x7d,confirmation=0x80)),**{'await':True})])
        self.assertIn(dict(op='set',path=['menu_open'],value=True),edge['effects'])
        self.assertEqual(flow['nodes'][edge['to']]['transitions'][0]['effects'],[dict(op='set',path=['menu_open'],value=False)])

    def test_save_prompt_text_takes_three_menu_rows(self):
        from asset_pipeline.field_events import save_prompt_text
        def block(rows):
            encoded=[bytes(ord(c)-ord('A')+32 if c.isupper() else ord(c)-ord('a')+61 if c.islower() else 16 if c==' ' else 96 for c in row)+b'\0' for row in rows]
            offset=4+2*len(rows);offsets=[]
            for text in encoded:offsets.append(offset);offset+=len(text)
            return struct.pack('<I',len(rows)-1)+struct.pack(f'<{len(rows)}H',*offsets)+b''.join(encoded)
        from asset_pipeline.text import messages
        text=block(['Save?','  ','    No       Yes'])
        self.assertEqual([row['text'] for row in messages(text)],['Save?','  ','    No       Yes'])
        self.assertEqual(save_prompt_text(text,0),dict(lines=['Save?'],choices=['No','Yes']))
        with self.assertRaisesRegex(ValueError,'outside the menu text'):save_prompt_text(text,1)
        with self.assertRaisesRegex(ValueError,'two answers'):save_prompt_text(block(['Save?',' ','Yes']),0)

    def test_texture_movie_stop_and_wait(self):
        # fe cb (800a0eb0) raises the stop request 800adb84 and yields; fe cc
        # (800a0e54) yields while movie state 800adb74 is nonzero.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fecb fecc 00')),field=71).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'],[dict(type='textures.movie_stop',args={},**{'await':False}),dict(type='wait',args=dict(ticks=1),**{'await':True})])
        waiting=[edge for node in flow['nodes'].values() for edge in node['transitions'] if edge.get('commands') and edge['commands'][0]['type']=='textures.movie_wait']
        self.assertEqual([edge['commands'] for edge in waiting],[[dict(type='textures.movie_wait',args=dict(until='stopped'),**{'await':True})]])

    def test_gear_record_copies_stay_rejected_with_their_owner(self):
        with self.assertRaisesRegex(ValueError,'Gear record bank'):FieldEventCompiler(bundle(bytes.fromhex('fee1 1080 0b80 00')),field=71).compile()

    def test_the_title_program_is_not_a_field_room(self):
        from asset_pipeline.field_events import compile_disc_field
        with self.assertRaisesRegex(ValueError,'compile_disc_title'):compile_disc_field(None,490)

    def test_name_slots_decode_the_menu_glyphs(self):
        from asset_pipeline.name_entry import NameEntryImporter
        raw=bytes.fromhex('2200440051001a002200440051000f000f000f00')
        self.assertEqual(NameEntryImporter.decode(raw),'Chu-Chu')
        self.assertEqual(NameEntryImporter.decode(bytes.fromhex('36004100480050003d00480048001a0012000f00')),'Weltall-2')
        with self.assertRaisesRegex(ValueError,'Unverified name glyph'):NameEntryImporter.decode(bytes.fromhex('5700')+bytes.fromhex('0f00')*9)
        # The Gear catalogue's pilot names are the same slots, not dialogue text (which reads 1a as the digit 4).
        from asset_pipeline.gear_equipment import GearEquipmentImporter
        kernel=bytearray(bytes.fromhex('0f00')*10*11);kernel[7*20:8*20]=raw;kernel[0:6]=bytes.fromhex('250041004500')
        self.assertEqual(GearEquipmentImporter.pilot_names(bytes(kernel)),['Fei']+['']*6+['Chu-Chu']+['']*3)
        importer=NameEntryImporter.__new__(NameEntryImporter)
        importer.names=['Fei','Elly','Citan','Bart','Billy','Rico','Emeralda','Chu-Chu','Maria','Citan','Emeralda']+['Gear%d'%index for index in range(20)]
        importer.table=bytes(0x20)+bytes([slot for index in range(31) for slot in ((2,2,9) if index==2 else (7,18,18) if index==7 else (index,index,index))])
        self.assertEqual(importer.entry(7),dict(Index=7,Slots=[7,18],MaxLength=9,Default='Chu-Chu'))
        self.assertEqual(importer.entry(2),dict(Index=2,Slots=[2,9],MaxLength=9,Default='Citan'))
        self.assertEqual(importer.entry(19),dict(Index=19,Slots=[19],MaxLength=10,Default='Gear8'))
        self.assertEqual([entry['Index'] for entry in importer.export_catalog([19,7,7])['Entries']],[7,19])

    def test_model_translation_binds_variables_as_signed_halfwords(self):
        code=struct.pack('<BBhHhB',0xfe,0x1d,6,0x400,-4,0xa0)+bytes([0])
        edge=FieldEventCompiler(bundle(code),field=4,static_models=(3,5)).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        scratch=['entities','0','query_target_coordinate']
        self.assertEqual(edge['effects'],[dict(op='copy',path=scratch,value_path=['vars','1024'],bits=16,signed=True)])
        self.assertEqual(edge['commands'],[dict(type='actor.motion',args=dict(actor=model,velocity_scale=30/64,velocity_x=6,velocity_y=4),args_from=dict(velocity_z=scratch),**{'await':False}) for model in ('3','5')])
        code=struct.pack('<BBHHHB',0xfe,0x1d,0x400,0x402,0x404,0)+bytes([0])
        edge=FieldEventCompiler(bundle(code),field=4,static_models=(3,)).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'][2],dict(op='copy',path=['entities','0','query_value'],value_path=['vars','1028'],bits=16,signed=True,scale=-1))
        self.assertEqual(edge['commands'][0]['args_from'],dict(velocity_x=['entities','0','query_coordinate'],velocity_z=scratch,velocity_y=['entities','0','query_value']))
        constant=FieldEventCompiler(bundle(struct.pack('<BBhhhB',0xfe,0x1d,64,0,-32,0xe0)+bytes([0])),field=4,static_models=(3,)).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(constant['commands'][0]['args'],dict(actor='3',velocity=[30.0,15.0,0.0]))

    def test_dynamic_point_orbit_matches_the_constant_fold(self):
        # Shared effect semantics: 32-bit integer math, table waves floored after
        # the 1/4096 quantum, and 16-bit signed stores into script variables.
        def wrap(value,bits):
            value&=(1<<bits)-1
            return value-(1<<bits) if value>>(bits-1) else value
        def run(effects,state):
            read=lambda effect,name:state[tuple(effect[name+'_path'])] if name+'_path' in effect else effect[name]
            for effect in effects:
                path=tuple(effect['path'])
                if effect['op']=='set':state[path]=effect['value']
                elif effect['op']=='copy':
                    value=state[tuple(effect['value_path'])]+effect.get('offset',0)
                    state[path]=wrap(value,effect['bits']) if 'bits' in effect else value
                elif effect['op']=='math':
                    left,right=state[path],read(effect,'value')
                    value=left*right if effect['operator']=='mul' else left+right if effect['operator']=='add' else left>>right
                    self.assertIn(effect['operator'],('mul','add','shift_right'))
                    state[path]=wrap(value,effect['bits'])
                elif effect['op']=='wave':
                    self.assertEqual((effect['period'],effect['quantum'],effect['rounding']),(4096,1/4096,'floor'))
                    shape=math.sin if effect['shape']=='sine' else math.cos
                    sample=round(shape(math.fmod(read(effect,'phase'),4096)/4096*math.tau)*4096)/4096
                    state[path]=math.floor(sample*read(effect,'amplitude'))
                else:self.fail(effect['op'])
        operands=[(300,-200,50,1234,-17,640),(-7,9,-1000,-3000,45,91),(0,0,0,0x7ff,90,2000),(12,34,56,4095,-90,441),(-32000,5,7,513,33,-128)]
        for values in operands:
            constant=FieldEventCompiler(bundle(struct.pack('<B6hB3H',0xeb,*values,0xfc,0x40c,0x40e,0x410)+bytes([0])),field=4).compile()['flow']['nodes']['pc.0000']['transitions'][0]['effects']
            expected=[effect['value'] for effect in constant]
            for flags in (0x00,0xe0,0xc0,0xec,0x14,0x08):
                words=[value if flags&mask else 0x400+index*2 for index,(value,mask) in enumerate(zip(values,(0x80,0x40,0x20,0x10,0x08,0x04)))]
                code=b'\xeb'+b''.join(struct.pack('<h' if flags&mask else '<H',word) for word,mask in zip(words,(0x80,0x40,0x20,0x10,0x08,0x04)))+struct.pack('<B3H',flags,0x400,0x402,0x404)+bytes([0])
                effects=FieldEventCompiler(bundle(code),field=4).compile()['flow']['nodes']['pc.0000']['transitions'][0]['effects']
                state={('vars',str(0x400+index*2)):value for index,value in enumerate(values)}
                run(effects,state)
                # The destinations alias the origin operands on purpose.
                self.assertEqual([state[('vars',str(address))] for address in (0x400,0x402,0x404)],expected,(values,flags))
                self.assertTrue(all(effect['path'][0]=='entities' or effect['op']=='copy' and effect['bits']==16 for effect in effects))

    def test_button_mask_is_a_raw_pad_word_reset_per_field(self):
        # d5: 800b217a = raw word@1; 80074754 ANDs pad 1 with it.
        for code,mask in (('d5 7f f9',0xf97f),('d5 00 00',0),('d5 ff ff',0xffff),('d5 3f ff',0xff3f)):
            edge=FieldEventCompiler(bundle(bytes.fromhex(code+' 00')),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['effects'],[dict(op='set',path=['input','enabled_mask'],value=mask)])
            self.assertEqual((edge['commands'],edge['to']),([],'pc.0003'))
        # L1 and R1 share the runtime's one manual-rotation switch.
        for code in ('d5 fb ff','d5 f7 ff'):
            with self.assertRaisesRegex(ValueError,'splits the camera rotation pair'):FieldEventCompiler(bundle(bytes.fromhex(code+' 00')),field=14).compile()

    def test_camera_snapshot_registers_are_filled_read_and_overwritten(self):
        registers=lambda name:['presentation','camera','snapshot',name]
        fill=[dict(op='copy',path=registers(name),value_path=['presentation','camera','follow',name]) for name in ('heading','pitch','distance')]
        # fe 6d refreshes the three registers and nothing else.
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe 6d 00')),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual((edge['effects'],edge['commands'],edge['to']),(fill,[],'pc.0002'))
        # f0: heading, pitch, distance into three variables.
        edge=FieldEventCompiler(bundle(bytes.fromhex('f0 44 04 40 04 42 04 00')),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['to'],'pc.0007')
        self.assertEqual([(effect['op'],effect['path'],effect['value_path'],effect['bits']) for effect in edge['effects']],
                         [('copy',['vars',str(variable)],registers(name),16) for variable,name in ((0x444,'heading'),(0x440,'pitch'),(0x442,'distance'))])
        # af/b0/b1: byte@3 zero reads the register, otherwise the raw word@1 replaces it.
        for opcode,name in ((0xaf,'heading'),(0xb0,'pitch'),(0xb1,'distance')):
            edge=FieldEventCompiler(bundle(bytes((opcode,0x0a,0x04,0,0))),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['to'],'pc.0004')
            self.assertEqual({key:edge['effects'][0][key] for key in ('op','path','value_path')},dict(op='copy',path=['vars','1034'],value_path=registers(name)))
            edge=FieldEventCompiler(bundle(bytes((opcode,0x00,0xfe,1,0))),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            self.assertEqual(edge['effects'],[dict(op='set',path=registers(name),value=0xfe00 if opcode==0xb1 else -0x200)])

    def test_camera_goal_reads_differ_from_the_drawn_position_reads(self):
        # ad / ae: integer parts of the target / eye goal in x, z, y order.
        for code,component in (('ad 0c 04 0e 04 10 04','target'),('ae 12 04 14 04 16 04','eye')):
            edge=FieldEventCompiler(bundle(bytes.fromhex(code+' 00')),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
            first=0x40c if component=='target' else 0x412
            self.assertEqual(edge['to'],'pc.0007')
            self.assertEqual([(effect['path'],effect['value_path'],effect['scale'],effect['rounding'],effect['bits']) for effect in edge['effects']],
                             [(['vars',str(first+index*2)],['presentation','camera',component,'goal',axis],scale,'floor',16) for index,(axis,scale) in enumerate((('x',64),('z',64),('y',-64)))])
        # fe a8 keeps reading the eased position that retail draws from.
        edge=FieldEventCompiler(bundle(bytes.fromhex('fe a8 0c 04 0e 04 10 04 00')),field=14).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['effects'][0]['value_path'],['presentation','camera','target','current','x'])

    def test_camera_geometry_restores_a_snapshot_through_variable_operands(self):
        # a0: sector 0, pitch 25, distance from the variable an f0 filled.
        flow=FieldEventCompiler(bundle(bytes.fromhex('a0 00 80 19 80 42 04 a0 08 00 1e 80 00 82 a0 01 80 1e 80 00 82 00')),field=14).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'],[dict(type='camera.geometry',args=dict(sector=0,pitch=25),args_from=dict(focal=['vars','1090']),**{'await':False})])
        self.assertEqual(flow['nodes']['pc.0007']['transitions'][0]['commands'],[dict(type='camera.geometry',args=dict(pitch=30,focal=512),args_from=dict(sector=['vars','8']),**{'await':False})])
        self.assertEqual(flow['nodes']['pc.000e']['transitions'][0]['commands'][0]['args'],dict(azimuth=5*math.pi/4,pitch=30,vertical_fov=math.degrees(2*math.atan(112/512)),distance=16.0,sprite_near=4.0))

    def test_variable_sound_omits_values_its_flow_draws_again(self):
        from asset_pipeline.field_events import bind_variable_sounds
        # Field 290's sound test: a8 draws var[0x434]; 02 .. 40 jumps past the redraw unless it equals 3
        # (as 300, 335..350, 408, 409 there); 01 redraws; 74 plays. The play never reads 0 or 3.
        flow=FieldEventCompiler(bundle(bytes.fromhex('a8 34 04 05 80 02 34 04 03 00 40 10 00 01 00 00 74 34 04 00')),field=14).compile()['flow']
        flow['id']='field.14.actor.0.script.0'
        tables=bind_variable_sounds([flow],{})
        self.assertEqual(tables,{('vars','1076'):{str(value):value for value in (1,2,4,5)}})

    def test_variable_sound_selects_from_the_values_its_variable_can_hold(self):
        from asset_pipeline.field_events import bind_variable_sounds
        # a8: var[0x434] = random 0..5; 35: var[0x434] = 9; 74: play var[0x434].
        flow=FieldEventCompiler(bundle(bytes.fromhex('a8 34 04 05 80 35 34 04 09 00 40 74 34 04 74 07 80 00')),field=14).compile()['flow']
        play=flow['nodes']['pc.000b']['transitions'][0]
        self.assertEqual(play['commands'],[dict(type='sound.play',args=dict(assets={},volume=1.0,pan=0.0,channel=3),args_from=dict(asset=['vars','1076']),**{'await':False})])
        self.assertEqual(play['to'],'pc.000e')
        self.assertEqual(flow['nodes']['pc.000e']['transitions'][0]['commands'],[dict(type='sound.play',args=dict(asset=7,volume=1.0,pan=0.0,channel=3),**{'await':False})])
        tables=bind_variable_sounds([flow],{})
        # The flow owns every write, so the play reads the 9 stored just before it.
        self.assertEqual(tables,{('vars','1076'):{'9':9}})
        self.assertEqual(play['commands'][0]['args']['assets'],tables[('vars','1076')])
        # Another flow's write can land between them: the table keeps every value the variable can hold.
        # Zero is the voiceless sound; the runtime releases the channel for it.
        other=FieldEventCompiler(bundle(bytes.fromhex('35 34 04 0b 00 40 00')),field=14).compile()['flow']
        flow['id'],other['id']='field.14.actor.0.script.0','field.14.actor.1.script.0'
        tables=bind_variable_sounds([flow,other],{})
        self.assertEqual(tables,{('vars','1076'):{str(value):value for value in (1,2,3,4,5,9,11)}})
        # A write that is neither a literal nor a bounded draw defeats the proof.
        flow=FieldEventCompiler(bundle(bytes.fromhex('35 34 04 36 04 00 74 34 04 00')),field=14).compile()['flow']
        with self.assertRaisesRegex(ValueError,'unbounded write: copy'):bind_variable_sounds([flow],{})
        flow=FieldEventCompiler(bundle(bytes.fromhex('74 34 04 00')),field=14).compile()['flow']
        with self.assertRaisesRegex(ValueError,'never assigned a sound'):bind_variable_sounds([flow],{})
        with self.assertRaisesRegex(ValueError,'unbounded write: copy'):bind_variable_sounds([flow],{'field.tick':dict(effects=[dict(op='copy',path=['vars','1076'],scope='facts',value_path=['x'])])})

    def test_variable_texture_copy_selects_among_installed_patches(self):
        from asset_pipeline.field_events import bind_variable_patches
        # Field 542: 35 sets var[0x404]=16, 38 steps it by 16, and e1
        # (80091bbc, 14 bytes) copies (704,var,27,16) to (704,0); byte@13
        # 0xbc leaves only the source row variable.
        code=bytes.fromhex('35 0404 1000 40  38 0404 1000 40  e1 c002 0404 1b00 1000 c002 0000 bc  e1 c002 2000 1b00 1000 c002 0000 fc 00')
        flow=FieldEventCompiler(bundle(code),field=70).compile()['flow']
        copy=flow['nodes']['pc.000c']['transitions'][0]['commands'][0]
        self.assertEqual(copy,dict(type='textures.patch',args=dict(patch='000c',rectangle=[704,None,27,16,704,0]),args_from=dict(sy=['vars','1028']),**{'await':False}))
        self.assertEqual(flow['nodes']['pc.001a']['transitions'][0]['commands'],[dict(type='textures.patch',args=dict(patch='001a'),**{'await':False})])
        rectangles=bind_variable_patches([flow],{})
        # Zero, the literal and every 16-row step that keeps the copy in VRAM.
        self.assertEqual(copy['args'],dict(patches={str(row):f'000c.{row}' for row in range(0,512-16+1,16)}))
        self.assertEqual(copy['args_from'],dict(sy=['vars','1028']))
        self.assertEqual(rectangles['000c.48'],[704,48,27,16,704,0])
        self.assertEqual(len(rectangles),32)
        # Field 321: both destination words are variables with literal writes only.
        code=bytes.fromhex('35 0804 2402 40  35 0a04 a400 40  35 0804 7002 40  e1 8001 0000 0d00 5500 0804 0a04 f0 00')
        flow=FieldEventCompiler(bundle(code),field=70).compile()['flow']
        copy=flow['nodes']['pc.0012']['transitions'][0]['commands'][0]
        rectangles=bind_variable_patches([flow],{})
        self.assertEqual(copy['args']['patches'],{f'{x}.{y}':f'0012.{x}.{y}' for x in (0,548,624) for y in (0,164)})
        self.assertEqual(rectangles['0012.624.164'],[384,0,13,85,624,164])
        # Any other write, a variable size, or too many values defeat the proof.
        flow=FieldEventCompiler(bundle(bytes.fromhex('35 0404 0604 00  e1 c002 0404 1b00 1000 c002 0000 bc 00')),field=70).compile()['flow']
        with self.assertRaisesRegex(ValueError,'vars/1028 has an unbounded write: copy'):bind_variable_patches([flow],{})
        flow=FieldEventCompiler(bundle(bytes.fromhex('e1 c002 0000 0404 1000 c002 0000 dc 00')),field=70).compile()['flow']
        with self.assertRaisesRegex(ValueError,'variable texture copy size'):bind_variable_patches([flow],{})
        flow=FieldEventCompiler(bundle(bytes.fromhex('38 0404 0100 40  e1 c002 0404 1b00 1000 c002 0000 bc 00')),field=70).compile()['flow']
        with self.assertRaisesRegex(ValueError,'selects among 497 patches'):bind_variable_patches([flow],{})
        with self.assertRaisesRegex(ValueError,'unknown texture copy flags'):FieldEventCompiler(bundle(bytes.fromhex('e1 c002 0000 1b00 1000 c002 0000 fd 00')),field=70).compile()

    def test_strip_velocity_with_a_variable_bank_binds_its_operands(self):
        # fe 40 (80092148, 8 bytes): bank@2 and strip@4 are 800acdec operands,
        # the velocity the raw byte@6. Field 46 steps the bank in var[0x40c].
        edge=self.edge(bytes.fromhex('fe 40 0c04 0180 ff00'))
        self.assertEqual((edge['to'],edge['commands']),('pc.0008',[dict(type='textures.strips.velocity',args=dict(velocity=-1,strip=1),args_from=dict(animation=['vars','1036']),**{'await':False})]))
        edge=self.edge(bytes.fromhex('fe 40 0380 0c04 0400'))
        self.assertEqual(edge['commands'],[dict(type='textures.strips.velocity',args=dict(velocity=4,animation='3'),args_from=dict(strip=['vars','1036']),**{'await':False})])
        with self.assertRaisesRegex(ValueError,'Unbound texture strip velocity write'):self.edge(bytes.fromhex('fe 40 0c04 2080 0400'))
        with self.assertRaisesRegex(ValueError,'Unbound texture strip velocity write'):self.edge(bytes.fromhex('fe 40 0080 0080 0400'))

    def test_light_rows_past_the_matrix_alias_their_neighbouring_words(self):
        # Field 335. fe 3e (8008afd8) stores r,g,b at 800b223c+row*2, +6 and
        # +12: row 3 is light 0's green and blue words and the matrix pad.
        edge=self.edge(bytes.fromhex('fe 3e 0300 0008 0004 0002 f0'))
        self.assertEqual((edge['to'],edge['commands']),('pc.000b',[dict(type='lighting.directional',args=dict(id='0',color_space='linear',green=0.5,blue=0.25),**{'await':False})]))
        edge=self.edge(bytes.fromhex('fe 3e 0300 0804 0004 0002 b0'))
        self.assertEqual(edge['commands'][0]['args'],dict(id='0',color_space='linear',blue=0.25))
        self.assertEqual(edge['commands'][0]['args_from'],dict(green=['entities','0','query_color','r']))
        # fe 3d (8008aec8) stores x,y,z at 800b221c+row*6: row 3 is the light
        # matrix's pad and first translation word, which nothing loads.
        edge=self.edge(bytes.fromhex('fe 3d 0300 a40f f30f 08fe f0'))
        self.assertEqual((edge['to'],edge.get('commands',[]),edge.get('effects',[])),('pc.000b',[],[]))
        self.assertEqual(self.edge(bytes.fromhex('fe 3e 0200 0004 0004 0004 f0'))['commands'][0]['args'],dict(id='2',color_space='linear',red=0.25,green=0.25,blue=0.25))
        for source in ('fe 3e 0400 0008 0008 0008 f0','fe 3d 0400 0008 0008 0008 f0'):
            with self.assertRaisesRegex(ValueError,'Invalid light matrix row'):self.edge(bytes.fromhex(source))

    def test_movie_texture_requests_the_stream_and_fe61_waits_for_it(self):
        # fe 67 (8008ee14), field 243: file 0x0f (decoder file 17), frames 1..0x87,
        # mode 0, into (320,256,320,224); fe 61 (8008e9f8) then waits for 800adb7c.
        flow=FieldEventCompiler(bundle(bytes.fromhex('fe 67 0f80 0080 0180 8780 0080 4081 0081 4081 e080 fe61 00')),field=71).compile()['flow']
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['commands'],[dict(type='textures.movie',args=dict(movie='17.0.1-135',file_number=17,sector_offset=0,first_frame=1,frames=135,rectangle=[320,256,320,224]),**{'await':False})])
        self.assertEqual(flow['nodes']['pc.0000']['transitions'][0]['to'],'pc.0014')
        self.assertEqual(flow['nodes']['pc.0014']['transitions'][0]['commands'],[dict(type='textures.movie_wait',args=dict(until='started'),**{'await':True})])
        # Field 665's sector offset is var 0x400 (a disc 2 stream); the XA
        # audio bit 0x40 (loop mode 0xfe carries it) is not converted.
        with self.assertRaisesRegex(ValueError,'read from a variable'):self.edge(bytes.fromhex('fe 67 0680 0004 5784 df84 fe80 4081 0080 4081 e080'))
        with self.assertRaisesRegex(ValueError,'XA audio'):self.edge(bytes.fromhex('fe 67 0680 0080 5784 df84 fe80 4081 0080 4081 e080'))
        with self.assertRaisesRegex(ValueError,'unsupported texture movie'):self.edge(bytes.fromhex('fe 67 0f80 0080 0180 8780 0080 4081 0081 4081 f080'))
        # fe df (80086e1c) switches to the 640-wide picture display.
        with self.assertRaisesRegex(ValueError,'640-wide picture display mode'):self.edge(bytes.fromhex('fe df 0080'))

    def test_game_clock_instructions_set_typed_clock_state(self):
        # 94 (800945d4): variable 10 = minutes@1 << 8 | seconds@3, counter 0, mode ff; length 5.
        stopped=[dict(op='set',path=['clock','ticks'],value=0),dict(op='set',path=['clock','mode'],value=0xff)]
        edge=self.edge(bytes.fromhex('94 0580 1e80'))
        self.assertEqual((edge['to'],edge['commands']),('pc.0005',[]))
        self.assertEqual(edge['effects'],stopped+[dict(op='set',path=['vars','10'],value=0x051e)])
        # Only the low byte of each operand reaches the word.
        self.assertEqual(self.edge(bytes.fromhex('94 0581 ff81'))['effects'][-1]['value'],0x05ff)
        # A variable operand is masked and packed through the actor's integer registers.
        edge=self.edge(bytes.fromhex('94 0004 1e80'))
        high,low=['entities','0','query_value'],['entities','0','query_coordinate']
        self.assertEqual(edge['effects'][2:],[
            dict(op='copy',path=high,value_path=['vars','1024']),dict(op='math',path=high,operator='bit_and',value=255,bits=32,signed=False),
            dict(op='set',path=low,value=0x1e),dict(op='math',path=low,operator='bit_and',value=255,bits=32,signed=False),
            dict(op='math',path=high,operator='shift_left',value=8,bits=32,signed=False),
            dict(op='math',path=high,operator='bit_or',value_path=low,bits=32,signed=False),
            dict(op='copy',path=['vars','10'],value_path=high,rounding='floor',bits=16,signed=True)])
        # 95 (80094650) stores its mode byte; 96 (8009468c) stops and rewinds the counter.
        edge=self.edge(bytes.fromhex('95 04'))
        self.assertEqual((edge['to'],edge['effects']),('pc.0002',[dict(op='set',path=['clock','mode'],value=4)]))
        edge=self.edge(bytes.fromhex('96'))
        self.assertEqual((edge['to'],edge['effects']),('pc.0001',stopped))

    def test_instant_party_travel_request_is_cleared_by_the_completed_formation(self):
        # fe b5 (80087fa4) increments 800b2348; fe 23 / fe 24 zero it when they complete.
        edge=self.edge(bytes.fromhex('feb5'))
        self.assertEqual((edge['to'],edge['commands']),('pc.0002',[]))
        self.assertEqual(edge['effects'],[dict(op='math',path=['party_move_instant'],operator='add',value=1,bits=16,signed=False)])
        clear=[dict(op='set',path=['party_move_instant'],value=0)]
        for code,following in (('fe23 c0ff 8000 0001 00ff 4000 c0fe fc fd80 ff80 0280','pc.0015'),('fe24','pc.0002')):
            nodes=FieldEventCompiler(bundle(bytes.fromhex(code)+b'\0'),field=21).compile()['flow']['nodes']
            self.assertEqual(nodes['pc.0000']['transitions'][0]['effects'],[])
            waiting=nodes['pc.0000.waiting']['transitions'][0]
            self.assertEqual((waiting['to'],waiting['effects']),(following,clear))

    def test_screen_clip_binds_literal_and_variable_rectangles(self):
        # fe 9e (8008efe4 -> 80071f64): x@2, y@4, width@6, height@8; length 10.
        edge=self.edge(bytes.fromhex('fe9e 0080 0080 4081 e080'))
        self.assertEqual(edge['to'],'pc.000a')
        self.assertEqual(edge['commands'],[dict(type='screen.clip',args=dict(rectangle=[0,0,320,224]),**{'await':False})])
        edge=self.edge(bytes.fromhex('fe9e 2204 6f80 1e04 0180'))
        self.assertEqual(edge['commands'],[dict(type='screen.clip',args=dict(rectangle=[0,111,0,1]),args_from=dict(x=['vars','1058'],width=['vars','1054']),**{'await':False})])

    def test_walkmesh_layer_branch_resolves_actors_and_party_slots(self):
        # fe 05 (80095cc4): actor@2, layer@3, jump@5; length 7.
        edges=FieldEventCompiler(bundle(bytes.fromhex('fe05 fb 0180 0800 00 00')),field=21).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual(edges[0]['when'],dict(path=['entities','0','walkmesh_layer'],op='eq',value=1))
        self.assertEqual([edge['to'] for edge in edges],['pc.0007','pc.0008'])
        edges=FieldEventCompiler(bundle(bytes.fromhex('fe05 00 0204 0800 00 00')),field=21).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual(edges[0]['when'],dict(path=['entities','0','walkmesh_layer'],op='eq',value_path=['vars','1026']))
        # A party selector follows the slot's live actor; an empty slot takes the jump.
        for selector,slot in ((0xff,'0'),(0xfe,'1'),(0xfd,'2')):
            edges=FieldEventCompiler(bundle(bytes((0xfe,5,selector))+bytes.fromhex('0080 0800 00 00')),field=21).compile()['flow']['nodes']['pc.0000']['transitions']
            self.assertEqual(edges[0]['when'],{'all':[dict(path=['party_actors',slot],value=0),dict(path=['entities','0','walkmesh_layer'],op='eq',value=0)]})
            self.assertEqual([(edge['to'],'when' in edge) for edge in edges],[('pc.0007',True),('pc.0008',False)])
        with self.assertRaisesRegex(ValueError,'Unresolved walkmesh-layer actor'):
            FieldEventCompiler(bundle(bytes.fromhex('fe05 05 0180 0800 00 00')),field=21).compile()

    def test_surface_push_scale_and_heading_are_typed_field_state(self):
        # fe 39 (8008d230): signed 12-bit fixed operand@2 stored at 800b218c; length 4.
        # 7f (80095300): operand@1 stored at 800b2178, added to the material direction at 800826b4; length 3.
        path=['presentation','surface_push','scale']
        edge=self.edge(bytes.fromhex('fe39 0088'))
        self.assertEqual((edge['to'],edge['effects'],edge['commands']),('pc.0004',[dict(op='set',path=path,value=0x800)],[]))
        self.assertEqual(self.edge(bytes.fromhex('fe39 0204'))['effects'],[dict(op='copy',path=path,value_path=['vars','1026'])])
        path=['presentation','surface_push','heading']
        edge=self.edge(bytes.fromhex('7f c281'))
        self.assertEqual((edge['to'],edge['effects'],edge['commands']),('pc.0003',[dict(op='set',path=path,value=0x1c2)],[]))
        self.assertEqual(self.edge(bytes.fromhex('7f 0204'))['effects'],[dict(op='copy',path=path,value_path=['vars','1026'])])

    def test_reversed_controls_store_their_byte(self):
        # fe d9 (80087a7c): byte@2 stored at 800b2354; length 3.
        for value in (1,0):
            edge=self.edge(bytes((0xfe,0xd9,value)))
            self.assertEqual((edge['to'],edge['effects'],edge['commands']),('pc.0003',[dict(op='set',path=['input','reversed'],value=value)],[]))

    def test_control_transfer_selects_party_slots_and_actors(self):
        # fe b6 (80087e98): actor selector byte@2 through 8009cdb4; length 3.
        control=lambda actor:[dict(type='actor.control',args=dict(actor=actor),**{'await':False})]
        for selector,slot in ((0xff,'0'),(0xfe,'1'),(0xfd,'2')):
            edges=FieldEventCompiler(bundle(bytes((0xfe,0xb6,selector,0))),field=69).compile()['flow']['nodes']['pc.0000']['transitions']
            self.assertEqual(edges[0],dict(automatic=True,when=dict(path=['party_actors',slot],value=0),commands=control('0'),to='pc.0003'))
            # An empty party slot leaves control where it is.
            self.assertEqual(edges[-1],dict(automatic=True,to='pc.0003'))
        for selector in (0xfb,0x00):
            edge=self.edge(bytes((0xfe,0xb6,selector)))
            self.assertEqual((edge['to'],edge['effects'],edge['commands']),('pc.0003',[],control('0')))
        with self.assertRaisesRegex(ValueError,'Unresolved controlled actor'):
            self.edge(bytes((0xfe,0xb6,5)))

    def test_advanced_deathblows_are_campaign_state(self):
        # fe d1 (8008754c): sets bit 0x4000 of [8005a39c]+22b6; length 2.
        edge=self.edge(bytes.fromhex('fed1'))
        self.assertEqual((edge['to'],edge['effects'],edge['commands']),('pc.0002',[dict(op='set',path=['advanced_deathblows'],value=True)],[]))

    def test_follow_camera_height_mode_is_typed_field_state(self):
        # fe 25 (8008d5c8): byte@2 stored at 800b21cd; zero is the field-entry state; length 3.
        for value in (0,1):
            edge=self.edge(bytes((0xfe,0x25,value)))
            self.assertEqual((edge['to'],edge['effects'],edge['commands']),('pc.0003',[dict(op='set',path=['presentation','camera','follow','track_height'],value=value)],[]))

    def test_movement_class_flags_reach_the_body(self):
        # f8 on flags0 bits 0x200/0x400 changes the classes the walkmesh tests (8007c298, 8007c9c0).
        physics=[dict(type='actor.physics',args=dict(actor='0'),args_from=dict(movement_class=['entities','0','movement_class']),**{'await':False})]
        for code,operator,value in (('f8 04 0004','bit_and',~0x400),('f8 00 0002','bit_or',0x200),('f8 04 0006','bit_and',~0x600)):
            edge=self.edge(bytes.fromhex(code))
            self.assertEqual(edge['effects'],[dict(op='math',path=['entities','0','flags0'],operator=operator,value=value,bits=32,signed=False)])
            self.assertEqual((edge['to'],edge['commands']),('pc.0004',physics))
        # The initialisers' own class bit keeps its flag-only form; other bits stay rejected.
        self.assertEqual(self.edge(bytes.fromhex('f8 00 0001'))['commands'],[])
        with self.assertRaisesRegex(ValueError,'Untranslated field flag behavior flags0/0x1400'):
            self.edge(bytes.fromhex('f8 04 0014'))

    def test_gear_launch_stores_its_registers_and_clears_the_counter(self):
        # fe ae (80096af4): enable@2, animation@4, ticks@6 through 800acdec; the counter is cleared; length 8.
        edge=self.edge(bytes.fromhex('feae 0180 0480 1080'))
        self.assertEqual(edge['to'],'pc.0008')
        self.assertEqual(edge['effects'],[dict(op='set',path=['input','boost',name],value=value) for name,value in (('enabled',1),('animation',4),('ticks',16),('counter',0))])
        edge=self.edge(bytes.fromhex('feae 0000 0480 0204'))
        self.assertEqual(edge['effects'][0],dict(op='copy',path=['input','boost','enabled'],value_path=['vars','0']))
        self.assertEqual(edge['effects'][2],dict(op='copy',path=['input','boost','ticks'],value_path=['vars','1026']))

    def test_rig_bone_point_completes_with_source_coordinates(self):
        # fe af (8008800c): slot@2, bone@4, x/y/z@6/8/10, flags@12, outputs @13/15/17; length 19.
        nodes=FieldEventCompiler(bundle(bytes.fromhex('feaf 0100 1500 ceff 2003 2c01 f8 1004 1404 1204 00')),field=21).compile()['flow']['nodes']
        edge=nodes['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'],[dict(type='rig.bone_point',args=dict(slot=1,bone=21,point=[-50,800,300]),**{'await':True})])
        waiting=nodes['pc.0000.waiting']['transitions'][0]
        self.assertEqual(waiting['to'],'pc.0013')
        self.assertEqual(waiting['effects'],[dict(op='copy',path=['vars',address],scope='facts',value_path=[axis],rounding='floor',bits=16,signed=True) for address,axis in (('1040','x'),('1044','y'),('1042','z'))])
        # Variable local coordinates stay bound; a variable slot or bone has no installed owner.
        edge=FieldEventCompiler(bundle(bytes.fromhex('feaf 0000 0000 0004 0000 0204 d0 1004 1404 1204 00')),field=21).compile()['flow']['nodes']['pc.0000']['transitions'][0]
        self.assertEqual(edge['commands'][0]['args'],dict(slot=0,bone=0,point=[0,0,0]))
        self.assertEqual(edge['commands'][0]['args_from'],dict(x=['vars','1024'],z=['vars','1026']))
        for flags in ('78','b8'):
            with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):
                FieldEventCompiler(bundle(bytes.fromhex('feaf 0004 0000 0000 0000 0000 '+flags+' 1004 1404 1204 00')),field=21).compile()

    def test_background_colour_binds_variable_bytes(self):
        # e7 (80091a78) and fe 3f (8008b0e8) store the low byte of three 800acdec operands.
        for code,following in (('e7 ff80 8080 0080','pc.0007'),('fe3f ff80 8080 0080','pc.0008')):
            edge=self.edge(bytes.fromhex(code))
            self.assertEqual((edge['to'],edge['effects']),(following,[]))
            self.assertEqual(edge['commands'],[dict(type='screen.background',args=dict(color=[1,128/255,0]),**{'await':False})])
        scratch=['entities','0','query_value']
        for code in ('e7 0004 8080 0204','fe3f 0004 8080 0204'):
            edge=self.edge(bytes.fromhex(code))
            self.assertEqual(edge['commands'],[dict(type='screen.background',args=dict(color=[0,128/255,0]),args_from=dict(red=['entities','0','query_color','r'],blue=['entities','0','query_color','b']),**{'await':False})])
            self.assertEqual(edge['effects'],[step for variable,channel in (('1024','r'),('1026','b')) for step in (
                dict(op='copy',path=scratch,value_path=['vars',variable]),dict(op='math',path=scratch,operator='bit_and',value=255,bits=32,signed=False),
                dict(op='copy',path=['entities','0','query_color',channel],value_path=scratch,scale=1/255))])

    def test_literal_or_variable_operands_bind_where_the_command_accepts_them(self):
        # 87 (80096790): progress through 800acdec.
        self.assertEqual(self.edge(bytes.fromhex('87 1c00'))['effects'],[dict(op='copy',path=['vars','0'],value_path=['vars','28'],rounding='floor',bits=16,signed=True)])
        self.assertEqual(self.edge(bytes.fromhex('87 3680'))['effects'],[dict(op='set',path=['vars','0'],value=0x36)])
        # db (80091f84): channel@1 and strength@3.
        command=self.edge(bytes.fromhex('db 2804 2404'))['commands'][0]
        self.assertEqual(command['args'],dict(actor='0',divisor=4096,maximum=4095))
        self.assertEqual(command['args_from'],dict(index=['vars','1064'],value=['unsigned_vars','1060']))
        command=self.edge(bytes.fromhex('db 2804 0088'))['commands'][0]
        self.assertEqual((command['args'],command['args_from']),(dict(actor='0',value=2048/4096),dict(index=['vars','1064'])))
        # fe 5d (8008f6a8): sound@2, pan@4, volume@6.
        edge=self.edge(bytes.fromhex('fe5d 5f80 1404 1604'))
        self.assertEqual(edge['effects'],[dict(op='copy',path=['entities','0','query_color','r'],value_path=['vars','1044'],scale=1/64,offset=-1),dict(op='copy',path=['entities','0','query_color','g'],value_path=['vars','1046'],scale=1/127)])
        self.assertEqual(edge['commands'],[dict(type='sound.play',args=dict(asset=0x5f,channel=3),args_from=dict(pan=['entities','0','query_color','r'],volume=['entities','0','query_color','g']),**{'await':False})])
        self.assertEqual(self.edge(bytes.fromhex('fe5d 5f80 4080 7f80'))['commands'],[dict(type='sound.play',args=dict(asset=0x5f,channel=3,pan=0.0,volume=1.0),**{'await':False})])
        # fe 93 (80089574): the two delays bind; mode operands stay literal.
        command=self.edge(bytes.fromhex('fe93 0180 2804 0480 0080 0180'))['commands'][0]
        self.assertEqual(command['args'],dict(actor='0',shape='4',random_rotation=False,range_mode='random',sorting=1,start_delay=1))
        self.assertEqual(command['args_from'],dict(end_delay=['vars','1064']))
        with self.assertRaisesRegex(ValueError,'unimplemented variable command operand'):self.edge(bytes.fromhex('fe93 0180 0280 2804 0080 0180'))

    def test_dialogue_window_style_copies_variable_components(self):
        # d0 (8009cee0): x, y, width*3 (byte), height (byte), flags through 800acdec.
        style=['entities','0','dialogue_style']
        self.assertEqual(self.edge(bytes.fromhex('d0 0680 0880 5080 0481 4081'))['effects'],[dict(op='set',path=style,value=dict(x=6,y=8,width=240,height=4,flags=0x140))])
        self.assertEqual(self.edge(bytes.fromhex('d0 0604 0804 0a04 0c04 4081'))['effects'],[
            dict(op='copy',path=style+['x'],value_path=['vars','1030']),dict(op='copy',path=style+['y'],value_path=['vars','1032']),
            dict(op='copy',path=style+['width'],value_path=['vars','1034'],scale=3,bits=8,signed=False),dict(op='copy',path=style+['height'],value_path=['vars','1036'],bits=8,signed=False),
            dict(op='set',path=style+['flags'],value=0x140)])

    def test_variable_item_removal_decrements_and_frees_the_emptied_slot(self):
        # 8d (8009640c) reads the item through 800acdec.
        nodes=FieldEventCompiler(bundle(bytes.fromhex('8d 3004 00')),field=69).compile()['flow']['nodes']
        count=['entities','0','item_count'];cursor=['entities','0','inventory_slot'];item=['vars','1072']
        self.assertEqual(nodes['pc.0000']['transitions'][0]['effects'],[dict(op='copy',path=count,value_path=['inventory'],index_path=item,default=0)])
        take=nodes['pc.0000.take']['transitions'];decrement=[dict(op='math',path=count,operator='sub',value=1,bits=8,signed=False),dict(op='copy',path=['inventory'],target_index_path=item,value_path=count)]
        self.assertEqual(take[0],dict(automatic=True,when=dict(path=count,op='gt',value=1),effects=decrement,to='pc.0003'))
        self.assertEqual(take[2],dict(automatic=True,when={'all':[dict(path=count,value=1),dict(path=item,op='gte',value=256),dict(path=item,op='lt',value=512)]},effects=decrement+[dict(op='array_find',path=cursor,value_path=['inventory_slots','1'],needle_path=item)],to='pc.0000.bank.1'))
        self.assertEqual(take[-1],dict(automatic=True,to='pc.0003'))
        self.assertEqual(nodes['pc.0000.bank.1']['transitions'],[dict(automatic=True,when=dict(path=cursor,op='gte',value=0),effects=[dict(op='array_set',path=['inventory_slots','1'],index_path=cursor,value=-1)],to='pc.0003'),dict(automatic=True,to='pc.0003')])

    def test_immediate_comparison_keeps_only_its_constant_branch(self):
        # 02 with control 0xc0 (800a1d1c): two signed immediates.
        for code,target in (('02 fe00 fe00 c0 0900 00 00','pc.0008'),('02 fe00 ff00 c0 0900 00 00','pc.0009'),('02 ffff 0100 c3 0900 00 00','pc.0008'),('02 0400 0600 c9 0900 00 00','pc.0008'),('02 0400 0600 ca 0900 00 00','pc.0008'),('02 0600 0600 ca 0900 00 00','pc.0009')):
            edges=FieldEventCompiler(bundle(bytes.fromhex(code)),field=69).compile()['flow']['nodes']['pc.0000']['transitions']
            self.assertEqual([(edge['to'],edge.get('when') or None) for edge in edges],[(target,None)])

    def test_variable_mask_ands_the_destination_word(self):
        # 3e (8009d5b8): byte@5 bit 0x40 clear reads the mask from a variable.
        self.assertEqual(self.edge(bytes.fromhex('3e 0805 0a05 00'))['effects'],[dict(op='math',path=['vars','1288'],operator='bit_and',value_path=['vars','1290'],bits=16,signed=True)])

    def test_selected_actor_sprite_clip_matches_the_own_actor_form(self):
        # e0 (80091e98): actor@1, side@2, height@4, flags@6.
        code=bytearray(0x84+2*0x40);struct.pack_into('<I',code,0x80,2)
        compiled=lambda text:FieldEventCompiler(bytes(code)+bytes.fromhex(text),field=69).compile()['flow']['nodes']['pc.0000']['transitions']
        self.assertEqual(compiled('e0 01 0100 3200 c0 00')[0]['commands'],[dict(type='sprite.clip',args=dict(actor='1',side=1,height=50),**{'await':False})])
        self.assertEqual(compiled('e0 fb 0100 8204 80 00')[0]['commands'],[dict(type='sprite.clip',args=dict(actor='0',side=1),args_from=dict(height=['vars','1154']),**{'await':False})])
        edges=compiled('e0 fe 0200 ceff c0 00')
        self.assertEqual([(edge.get('when'),edge['to']) for edge in edges],[(dict(path=['party_actors','1'],value=0),'pc.0007'),(dict(path=['party_actors','1'],value=1),'pc.0007'),(None,'pc.0007')])
        self.assertEqual(edges[1]['commands'],[dict(type='sprite.clip',args=dict(actor='1',side=2,height=-50),**{'await':False})])
        with self.assertRaisesRegex(ValueError,'Unresolved sprite clip actor'):compiled('e0 07 0100 3200 c0 00')

    def test_party_slot_resources_load_into_variables(self):
        # fe ad (80096b58) reads HP, fe b4 (80096c40) EP: variable@2, slot@4.
        for ex,resource in (('ad','hp'),('b4','ep')):
            edges=FieldEventCompiler(bundle(bytes.fromhex('fe'+ex+' 1e04 01 00')),field=69).compile()['flow']['nodes']['pc.0000']['transitions']
            self.assertEqual(len(edges),12)
            self.assertEqual((edges[2]['when'],edges[2]['to']),(dict(path=['party','1'],value=2),'pc.0005'))
            self.assertEqual(edges[2]['effects'][0]['path'],['vars','1054']);self.assertEqual(edges[2]['effects'][0]['value_path'],['character_stats','2',resource])
            self.assertEqual((edges[-1].get('when'),edges[-1].get('effects'),edges[-1]['to']),(None,None,'pc.0005'))
        with self.assertRaisesRegex(ValueError,'outside the three party slots'):FieldEventCompiler(bundle(bytes.fromhex('fead 1e04 03 00')),field=69).compile()

    def test_surface_material_test_resolves_later_party_slots(self):
        # fe 06 (80095d6c): fe/fd select the second and third party slots; empty jumps to word@5.
        code=bytearray(0x84+2*0x40);struct.pack_into('<I',code,0x80,2)
        nodes=FieldEventCompiler(bytes(code)+bytes.fromhex('fe06 fe 9880 0800 00 00'),field=69).compile()['flow']['nodes']
        edges=nodes['pc.0000']['transitions']
        self.assertEqual([(edge.get('when'),edge['to']) for edge in edges],[(dict(path=['party_actors','1'],value=0),'pc.0000.waiting'),(dict(path=['party_actors','1'],value=1),'pc.0000.waiting'),(None,'pc.0008')])
        self.assertEqual(edges[1]['commands'],[dict(type='actor.surface_material',args=dict(actor='1'),**{'await':True})])
        self.assertEqual([edge['to'] for edge in nodes['pc.0000.branch']['transitions']],['pc.0007','pc.0008'])

    def test_particle_range_selector_outside_its_modes_changes_nothing(self):
        # fe bd (80088b68) ORs 0x80 for 1, 0x40 for 2 and zero otherwise.
        self.assertEqual(self.edge(bytes.fromhex('febd 0180 0080 0080'))['commands'][0]['args'],dict(actor='0',range_mode='circle'))
        self.assertEqual(self.edge(bytes.fromhex('febd 0280 0080 0080'))['commands'][0]['args'],dict(actor='0',range_mode='line'))
        for selector in ('0080','0a80'):
            # Zero is not "random": it leaves a circle or line flag set earlier in place.
            edge=self.edge(bytes.fromhex('febd '+selector+' 0080 0080'))
            self.assertEqual((edge['commands'],edge['effects'],edge['to']),([],[],'pc.0008'))

    def test_point_distance_measures_variables_or_signed_immediates(self):
        # fe 73 (8009861c): destination@2, points (a@4,b@6) and (c@8,d@10), immediate flags@12.
        edge=self.edge(bytes.fromhex('fe73 1204 0804 f6ff 0c04 1400 28'))
        own=['entities','0'];coordinate=own+['query_coordinate'];target=own+['query_target_coordinate'];total=own+['query_value']
        steps=[dict(op='math',path=coordinate,operator='sub',value_path=target,bits=32,signed=True),dict(op='math',path=coordinate,operator='mul',value_path=coordinate,bits=32,signed=True),dict(op='math',path=total,operator='add',value_path=coordinate,bits=32,signed=True)]
        self.assertEqual(edge['effects'],[dict(op='set',path=total,value=0),
            dict(op='copy',path=coordinate,value_path=['vars','1036']),dict(op='copy',path=target,value_path=['vars','1032']),*steps,
            dict(op='set',path=coordinate,value=20),dict(op='set',path=target,value=-10),*steps,
            dict(op='copy',path=['vars','1042'],value_path=own+['query_root'],rounding='floor',bits=16,signed=True)])
        self.assertEqual(edge['to'],'pc.000d')

    def test_sprite_owner_flag_set_keeps_only_the_live_flag(self):
        # f8 mode 0 with flags0 0x100: set by every sprite initialiser, tested by nothing but scripts.
        edge=self.edge(bytes.fromhex('f8 00 0001'))
        self.assertEqual((edge['commands'],edge['effects']),([],[dict(op='math',path=['entities','0','flags0'],operator='bit_or',value=0x100,bits=32,signed=False)]))
        with self.assertRaisesRegex(ValueError,'Untranslated field flag behavior flags0/0x100'):self.edge(bytes.fromhex('f8 04 0001'))

def field_bundle(scripts):
    """A field script whose actors each list their (slot, code) scripts."""
    result = bytearray(0x84 + len(scripts) * 0x40)
    struct.pack_into('<I', result, 0x80, len(scripts))
    code = bytearray(b'\x00')
    for actor, slots in enumerate(scripts):
        for slot, source in slots.items():
            struct.pack_into('<H', result, 0x84 + actor * 64 + slot * 2, len(code))
            code += bytes.fromhex(source)
    return bytes(result) + bytes(code)


class PartyReinitializationTests(unittest.TestCase):
    # Actor 0 controls the event; actors 1..3 start `16 <character>` for Fei, Citan and Bart.
    SCRIPTS = [{0: '00', 1: '00'}, {0: '16 00 80 00', 1: '00'}, {0: '16 02 80 00', 1: '00', 2: '00'}, {0: '16 03 80 00', 1: '00'}]

    def compile(self, code, slot=2, scripts=None):
        scripts = [dict(actor) for actor in (scripts or self.SCRIPTS)]
        scripts[0][slot] = code
        return FieldEventCompiler(field_bundle(scripts), field=15, actor=0, slot=slot).compile()['flow']

    def test_literal_party_join_reinitializes_the_characters_actor_after_initialization(self):
        flow = self.compile('fe 18 02 fe 1a 00')
        entry = flow['entry']
        present, placed = flow['nodes'][entry]['transitions']
        following = FieldEventCompiler.node_name(int(entry[3:], 16) + 5)
        self.assertEqual(present['to'], following)
        self.assertEqual(placed['to'], entry + '.load')
        # The staged character is known on this edge: no dynamic selection and nothing left staged.
        self.assertNotIn(dict(op='set', path=['party_load', 'character'], value=2), placed['effects'])
        self.assertNotIn(FieldEventCompiler.node_name(int(entry[3:], 16) + 3), flow['nodes'])
        reset, = flow['nodes'][entry + '.load']['transitions']
        self.assertNotIn('when', reset)
        self.assertEqual(reset['effects'], [
            dict(op='add', path=['entities', '2', 'script_generation'], value=1),
            dict(op='set', path=['entities', '2', 'flags0'], value=0xb0),
            dict(op='set', path=['entities', '2', 'flags4'], value=0x800)])
        self.assertEqual(reset['commands'], [dict(type='actor.reinitialize', args=dict(actor='2', leader=True), **{'await': False})])
        restart, = flow['nodes'][reset['to']]['transitions']
        self.assertEqual(restart['effects'], [dict(op='set', path=['entities', '2', 'initialized'], value=False), dict(op='add', path=['initialized_count'], value=-1)])
        joined, = flow['nodes'][restart['to']]['transitions']
        self.assertEqual(joined['when'], dict(path=['entities', '2', 'initialized'], value=True))
        self.assertEqual(joined['commands'], [dict(type='party.regroup', args={}, **{'await': False})])
        self.assertEqual(joined['to'], following)

    def test_party_join_without_a_character_actor_only_keeps_the_roster_change(self):
        flow = self.compile('fe 18 05 fe 1a 00')
        entry = flow['entry']
        load, = flow['nodes'][entry + '.load']['transitions']
        self.assertEqual(load.get('effects'), [])
        self.assertNotIn('commands', load)
        self.assertEqual(load['to'], FieldEventCompiler.node_name(int(entry[3:], 16) + 5))

    def test_variable_party_join_reinitializes_the_selected_characters_actor(self):
        flow = self.compile('fe c6 42 04 fe 1a 00')
        entry = flow['entry']
        following = FieldEventCompiler.node_name(int(entry[3:], 16) + 6)
        edges = flow['nodes'][entry]['transitions']
        placed = {edge['when']['value']: edge for edge in edges if edge.get('when', {}).get('path') == ['vars', '1090'] and edge['when'].get('value') != 255}
        self.assertEqual(sorted(placed), list(range(12)))
        self.assertEqual(placed[3]['to'], entry + '.load.3')
        reset, = flow['nodes'][entry + '.load.3']['transitions']
        self.assertEqual(reset['commands'][0]['args'], dict(actor='3', leader=True))
        self.assertEqual(flow['nodes'][entry + '.load.4']['transitions'], [dict(automatic=True, effects=[], to=following, source=reset['source'])])
        self.assertTrue(all(edge['to'] == following for edge in edges if edge['to'] not in {f'{entry}.load.{character}' for character in range(12)}))

    def test_detached_party_load_selects_the_staged_character_or_parks(self):
        # Reached by a jump, not from the instruction that staged the load.
        flow = self.compile('fe 1a 00')
        entry = flow['entry']
        edges = flow['nodes'][entry]['transitions']
        self.assertEqual([edge['when'] for edge in edges], [dict(path=['party_load', 'character'], value=character) for character in range(12)])
        self.assertEqual(edges[2]['effects'][0], dict(op='set', path=['party_load', 'character'], value=0xff))
        self.assertEqual(edges[2]['commands'][0]['args'], dict(actor='2', leader=True))
        self.assertEqual((edges[5]['effects'], 'commands' in edges[5]), ([dict(op='set', path=['party_load', 'character'], value=0xff)], False))
        # A join that is not followed by its load stages the character for it.
        staged = self.compile('fe 18 02 00')
        self.assertIn(dict(op='set', path=['party_load', 'character'], value=2), staged['nodes'][staged['entry']]['transitions'][1]['effects'])

    def test_party_load_during_initialization_only_clears_the_staged_character(self):
        flow = self.compile('fe 18 02 fe 1a 00', slot=0)
        entry = flow['entry']
        placed = flow['nodes'][entry]['transitions'][1]
        self.assertEqual(placed['to'], FieldEventCompiler.node_name(int(entry[3:], 16) + 3))
        self.assertIn(dict(op='set', path=['party_load', 'character'], value=2), placed['effects'])
        load, = flow['nodes'][placed['to']]['transitions']
        self.assertEqual(load['effects'], [dict(op='set', path=['party_load', 'character'], value=0xff)])
        self.assertEqual(load['commands'], [])

    def test_a_party_actor_cannot_reinitialize_its_own_running_script(self):
        scripts = [{0: '16 02 80 00', 1: '00'}, {0: '16 00 80 00', 1: '00'}]
        with self.assertRaisesRegex(ValueError, 'cannot reinitialize its own running script'):
            self.compile('fe 18 02 fe 1a 00', scripts=scripts)
        # A dynamically staged character faults at run time instead of being guessed.
        guarded = self.compile('fe 1a 00', scripts=scripts)
        own = guarded['nodes'][guarded['entry']]['transitions'][2]
        self.assertEqual(own['effects'][0]['op'], 'require')
        self.assertNotIn('commands', own)

    def catalog(self, extra=None, gears=False):
        scripts = [dict(actor) for actor in self.SCRIPTS] + [dict(actor) for actor in (extra or [])]
        scripts[0][2] = 'fe 18 02 fe 1a 00'
        source = field_bundle(scripts)
        flows = [FieldEventCompiler(source, field=15, actor=actor, slot=slot).compile()['flow'] for actor, slots in enumerate(scripts) for slot in slots]
        if gears:
            flows[0]['nodes'][flows[0]['entry']]['transitions'][0].setdefault('commands', []).append(dict(type='party.graphics', args=dict(gears=True, shadow_scale=1), **{'await': False}))
        requests = {f'{actor}.{slot}': dict(requested=0, running=0, completed=0, priority=7, order=0) for actor, slots in enumerate(scripts) for slot in slots}
        return flows, requests

    def test_reinitialized_actor_restarts_its_initializer_and_drops_its_script_slots(self):
        from asset_pipeline.field_events import link_party_reinitialization
        flows, requests = self.catalog()
        link_party_reinitialization(flows, requests)
        by_id = {flow['id']: flow for flow in flows}
        initializer = by_id['field.15.actor.2.script.0']
        self.assertTrue(initializer['repeatable'])
        self.assertEqual(initializer['enter'], [dict(op='copy', path=['requests', '2.0', 'generation'], value_path=['entities', '2', 'script_generation'])])
        self.assertEqual(initializer['end_when'], [dict(when=dict(path=['requests', '2.0', 'generation'], op='ne', value_path=['entities', '2', 'script_generation']), reason='slots_cleared')])
        for other in ('field.15.actor.1.script.0', 'field.15.actor.3.script.0'):
            self.assertNotIn('repeatable', by_id[other])
        caller = by_id['field.15.actor.0.script.2']
        reset, = caller['nodes'][caller['entry'] + '.load']['transitions']
        for name in ('2.0', '2.1', '2.2'):
            for phase in ('running', 'completed'):
                self.assertIn(dict(op='copy', path=['requests', name, phase], value_path=['requests', name, 'requested']), reset['effects'])
        self.assertFalse(any(effect.get('path', [])[:2] == ['requests', '3.1'] for effect in reset['effects']))
        # On foot nothing follows the pilot, and the conversion marker is not installed.
        joined, = caller['nodes'][caller['entry'] + '.load.reinitialize.2.joining']['transitions']
        self.assertEqual(joined['to'], FieldEventCompiler.node_name(int(caller['entry'][3:], 16) + 5))
        self.assertNotIn('party_reinitialized', joined['source'])

    def test_gear_graphics_also_reinitialize_the_gear_registered_for_the_joined_slot(self):
        from asset_pipeline.field_events import link_party_reinitialization
        flows, requests = self.catalog(extra=[{0: '5c 01 80 00'}], gears=True)
        link_party_reinitialization(flows, requests)
        by_id = {flow['id']: flow for flow in flows}
        caller = by_id['field.15.actor.0.script.2']
        following = FieldEventCompiler.node_name(int(caller['entry'][3:], 16) + 5)
        joining = caller['entry'] + '.load.reinitialize.2.joining'
        joined, = caller['nodes'][joining]['transitions']
        self.assertEqual(joined['to'], joining + '.gear')
        selection = caller['nodes'][joining + '.gear']['transitions']
        self.assertEqual(len(selection), 4)
        for slot, edge in enumerate(selection[:3]):
            self.assertEqual(edge['when'], {'all': [dict(path=['gear_graphics'], value=True), dict(path=['party', str(slot)], value=2), dict(path=['gear_actors', str(slot)], value=4)]})
            # The Gear is reset and initialized without the leader's placement or a second gather.
            self.assertEqual(edge['commands'], [dict(type='actor.reinitialize', args=dict(actor='4', leader=False), **{'await': False})])
            restart, = caller['nodes'][edge['to']]['transitions']
            self.assertEqual(restart['effects'], FieldEventCompiler.restart_effects(4))
            done, = caller['nodes'][restart['to']]['transitions']
            self.assertEqual((done['when'], done['to'], 'commands' in done), (dict(path=['entities', '4', 'initialized'], value=True), following, False))
        self.assertEqual((selection[3].get('when'), selection[3]['to']), (None, following))
        self.assertTrue(by_id['field.15.actor.4.script.0']['repeatable'])
