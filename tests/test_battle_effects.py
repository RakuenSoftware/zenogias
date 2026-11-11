"""Synthetic nested-effect conversion contracts; no retail scripts or images."""
import math
import struct
from copy import deepcopy
from types import SimpleNamespace
import unittest
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.battle_cinematic import BattleCinematicCompiler


class BattleEffectsTests(unittest.TestCase):
    def test_gear_effect_result_branch_inherits_the_actual_attack_outcome(self):
        for damage,frames in ((0,[1]),(5,[])):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<4H',1,4,0,2)+bytes.fromhex('f8 0700 05 be0100 8e')
            drawn=[];compiler.sprites[None]=SimpleNamespace(frame=drawn.append)
            args=dict(actor='3',record=dict(auxiliary_bundle=False,animation=0,scale=256,bone=0,offset=[0,0,0],flags=0,placement=0,absolute_yaw=False,yaw=0),context=dict(origin='3',target='0',damage_type=damage))
            compiler.compile('gear.effect',args,SimpleNamespace(scale=1))
            self.assertEqual(drawn,frames)

    def test_encounter_effect_assets_cannot_replace_another_encounters_drawings(self):
        import tempfile
        from PIL import Image
        with tempfile.TemporaryDirectory() as folder:
            manifests=[]
            for namespace in ('2.2','2.3'):
                compiler=BattleEffectCompiler(None,asset_namespace=namespace)
                compiler.sources[None]=struct.pack('<2H',0,2)+b'\x8e'
                compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,images={0:(Image.new('RGBA',(1,1)),dict(size=[1,1],offset=[0,0]))})
                compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(origin='0')))
                assets=compiler.install(folder);manifests.append(assets)
                self.assertIn('character.'+compiler.actors[0]['effect_asset'],assets)
            self.assertFalse(set(manifests[0])&set(manifests[1]))
            self.assertFalse({v['file'] for v in manifests[0].values()}&{v['file'] for v in manifests[1].values()})

    def test_serial_pool_keeps_sprite_and_model_bodies_distinct(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources[None]=struct.pack('<2H',0,6)+struct.pack('<2H',0x4700,2)+b'\x8e'
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        inherited=dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0)
        sprite=compiler.controller('sprite',None,0,None,inherited,dict(context=dict(origin='0')))
        model=compiler.controller('model',None,4,None,inherited,dict(context=dict(origin='0')))
        again=compiler.controller('sprite-again',None,0,None,inherited,dict(context=dict(origin='0')))
        self.assertNotEqual(sprite['actor'],model['actor'])
        self.assertEqual(sprite['actor'],again['actor'])
        self.assertEqual([actor['sprite'] for actor in compiler.actors],[True,False])

    def test_exclusive_gear_assignments_share_actors_and_concurrent_ones_do_not(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<2H',0,2)+b'\x8e'
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        inherited=dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0)
        def actor(identifier,exclusive):
            compiler.exclusive=exclusive
            try:return compiler.controller(identifier,None,0,None,inherited,dict(context=dict(origin='0')))['actor']
            finally:compiler.exclusive=None
        weltall=[actor('w.a',(('0',),(('0',0),))),actor('w.b',(('0',),(('0',0),)))]
        renmazuy=[actor('r.a',(('0',),(('0',6),))),actor('r.b',(('0',),(('0',6),)))]
        other_slot=actor('s1',(('1',),(('1',0),)))
        plain=actor('plain',None)
        self.assertEqual(len(set(weltall)),2);self.assertEqual(weltall,renmazuy)
        self.assertNotIn(other_slot,weltall);self.assertNotIn(plain,weltall+[other_slot])
        self.assertEqual(len(compiler.actors),4)

    def test_gear_requests_ignore_either_missing_native_mecha_pointer(self):
        compiler=BattleCinematicCompiler.__new__(BattleCinematicCompiler)
        compiler.context=dict(actors={'0':dict(rig=None),'3':dict(rig='gear')})
        for actor,source in (('0','3'),('3','0'),('0','0')):
            for animation in (0,25,38,67):
                command=dict(type='compiler.gear_request',args=dict(actor=actor,script_actor=source,action=animation))
                edge=dict(automatic=True,commands=[command],end='complete');flow=dict(id='request',nodes=dict(start=dict(transitions=[edge])))
                compiler.link_flow(flow);self.assertEqual(edge['commands'],[])

    def test_mixed_reaction_selects_result_before_target_drawing(self):
        compiler=BattleCinematicCompiler.__new__(BattleCinematicCompiler)
        compiler.context=dict(actors={'1':dict(rig=None,reaction_animations={1:1,8:8,9:9,10:12})})
        for damage,expected in ((-1,None),(0,12),(1,12),(2,None),(3,None),(4,9),(5,8),(6,None),(7,None)):
            command=dict(type='compiler.gear_reaction',args=dict(record=dict(animated=False,reactions=[10,11,8,9,1]),context=dict(target='1',origin='0',damage_type=damage)))
            edge=dict(automatic=True,commands=[command],end='complete');flow=dict(id='reaction',nodes=dict(start=dict(transitions=[edge])))
            compiler.link_flow(flow)
            self.assertEqual(edge['commands'],[] if expected is None else [dict(type='actor.animation',args=dict(actor='1',animation=expected))])

    def test_animated_gear_reaction_runs_the_attackers_script_on_the_recipient(self):
        # Retail 800aec2c: byte +4 selects 800aa564, whose 800aa934 call passes the attacking Gear as script source.
        import struct
        from types import SimpleNamespace
        def link(animated,flags,damage=0):
            compiler=BattleCinematicCompiler.__new__(BattleCinematicCompiler);requests=[]
            compiler.context=dict(actors={'0':dict(rig='attacker'),'3':dict(rig='recipient')})
            compiler.rigs={'recipient':SimpleNamespace(data1=[b'',b'',b'',b'x'],parts=lambda data:[bytes(12)+struct.pack('<H',flags)])}
            compiler.request=lambda flow,key,edge,index,args:requests.append(args)
            command=dict(type='compiler.gear_reaction',args=dict(actor='0',record=dict(animated=animated,reactions=[10,11,8,9,1]),context=dict(target='3',origin='0',damage_type=damage)))
            flow=dict(id='reaction',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=[command],end='complete')])))
            compiler.link_flow(flow);return requests
        self.assertEqual(link(True,0),[dict(actor='3',origin='3',target='0',action=10,script_actor='0')])
        self.assertEqual(link(False,0),[dict(actor='3',origin='3',target='0',action=10)])
        self.assertEqual(link(True,2),[dict(actor='3',origin='3',target='0',action=11)])
        self.assertEqual(link(True,0,4),[dict(actor='3',origin='3',target='0',action=9,script_actor='0')])
        compiler=BattleCinematicCompiler.__new__(BattleCinematicCompiler);compiler.context=dict(actors={'1':dict(rig=None,reaction_animations={10:12})})
        command=dict(type='compiler.gear_reaction',args=dict(actor='0',record=dict(animated=True,reactions=[10,11,8,9,1]),context=dict(target='1',origin='0',damage_type=0)))
        with self.assertRaisesRegex(ValueError,'sprite recipient'):
            compiler.link_flow(dict(id='reaction',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=[command],end='complete')]))))

    def test_model_controller_keeps_signed_scale_and_indexed_rotation_without_sprite_drawings(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<2H',0x4700,2)+bytes.fromhex('b8 01 e5 00 0a c8 ae 00 b5 00 e7 feff 30 8e')
        result=compiler.controller('modeled',None,0,None,dict(color=[128,128,128],scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='0',target='4')))
        actor=compiler.actors[0]
        self.assertFalse(actor['sprite']);self.assertNotIn('effect_asset',actor)
        self.assertEqual(actor['model'],-1)
        commands=[command for node in result['flow']['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]+result['enter_commands']
        self.assertFalse(any(command['type'] in ('sprite.style','actor.animation') for command in commands))
        self.assertEqual([command['args']['scale'] for command in commands if command['type']=='model.style' and 'scale' in command['args']][:2],[0,-4/4096])
        rotation=next(command for command in commands if 'angle_delta' in command.get('args_from',{}))
        self.assertEqual(rotation['type'],'model.style');self.assertTrue(rotation['args']['mirror_angle'])

    def test_native_drawing_dependencies_keep_children_and_companion_observers(self):
        compiler=BattleEffectCompiler(None)
        names=('root','root.pool_release','root.approach','child','inactive')
        compiler.world={name:dict(requested=0,completed=0) for name in names}
        compiler.catalog=[dict(id=name,entry='end',when=dict(path=['battle_effects',name,'requested'],op='gt',value_path=['battle_effects',name,'completed']),nodes={'end':dict(transitions=[dict(automatic=True,end='complete')])}) for name in names]
        compiler.catalog[0]['nodes']['end']['transitions'][0]['effects']=[dict(op='add',path=['battle_effects','child','requested'],value=1)]
        compiler.catalog[2]['when']=dict(path=['battle_effects','root','requested'],value=1)
        program=dict(catalog=compiler.catalog,world={},source=dict(native_combat=True))
        compiler.finalize(program,stable_identifiers=True)
        self.assertEqual(program['battle_dependencies'],[[1,2,3],[],[0],[],[]])
        self.assertEqual(len(program['catalog']),5)
        self.assertNotIn('root',str(program['catalog']))

    def test_shared_library_identifiers_do_not_depend_on_formation_catalog_order(self):
        published=[]
        for identifiers in (('shared.program','other.program'),('extra.program','other.program','shared.program')):
            compiler=BattleEffectCompiler(None)
            compiler.world={identifier:dict(requested=0,completed=0) for identifier in identifiers}
            compiler.catalog=[dict(id=identifier,entry='end',when=dict(path=['battle_effects',identifier,'requested'],op='gt',value_path=['battle_effects',identifier,'completed']),nodes={'end':dict(transitions=[dict(automatic=True,end='complete')])}) for identifier in identifiers]
            program=dict(catalog=compiler.catalog,world={})
            compiler.finalize(program,stable_identifiers=True)
            symbols={original:short for short,original in program['source']['symbols'].items()}
            published.append({identifier:symbols[identifier] for identifier in ('shared.program','other.program')})
            self.assertEqual(len(set(program['source']['symbols'])),len(program['source']['symbols']))
        self.assertEqual(published[0],published[1])

    def test_target_height_attachment_moves_with_flag_0x40(self):
        # 800202f4 indexes kind&0x3f for the offset; 80020a74 moves on 0x40.
        geometry={'4':dict(height_path=['battle_frames','4','frame_height'],extent_path=['battle_frames','4','frame_extent'])}
        for kind,moving in ((0x92,False),(0xd2,True)):
            compiler=BattleEffectCompiler(None,geometry)
            compiler.sources[None]=struct.pack('<2H',0,2)+bytes((0xbc,kind,0x8e))
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=1)
            result=compiler.controller('attached',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='0',target='4')))
            edges=[edge for node in result['flow']['nodes'].values() for edge in node['transitions']]
            command=next(command for edge in edges for command in edge.get('commands',[]) if command['type'] in ('actor.attach','actor.motion'))
            self.assertEqual(command['type'],'actor.motion' if moving else 'actor.attach')
            self.assertIn('destination_offset_y' if moving else 'offset_y',command['args_from'])
            reads=[effect['value_path'] for edge in edges for effect in edge.get('effects',[]) if effect['op']=='copy' and effect['path'][-1]=='attachment_extent']
            self.assertEqual(reads,[['battle_frames','4','frame_height']])

    def test_own_position_destination_captures_the_sprite_and_leaves_it_in_place(self):
        # 800202f4: kind&0x3f=0x18 reads the sprite's own position (80020428); 0x40 stores it as the
        # destination (80020a74) for the jump that op 89 (800ba768) aims at it.
        compiler=BattleEffectCompiler(None,{})
        compiler.sources[None]=struct.pack('<2H',0,2)+bytes.fromhex('bcd8 a908 a1c0 a308 89 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=1)
        result=compiler.controller('opening',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='0',target='0')))
        commands=[command for node in result['flow']['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type'] in ('actor.motion','actor.offset')]
        self.assertEqual(commands[0]['args'],dict(actor=result['actor'],destination_from_actor=result['actor'],capture_destination=True,position_quantum=1/64))
        self.assertEqual(commands[1]['args']['offset'],dict(x=16/64,y=0,z=0))
        self.assertTrue(commands[-1]['args']['ballistic'])
        compiler.sources[None]=struct.pack('<2H',0,2)+bytes.fromhex('bc98 8e')
        with self.assertRaises(ValueError):compiler.controller('placed',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='0',target='0')))

    def test_wide_byte_store_into_the_last_local_clears_the_scratch_byte(self):
        # Kernel 80020dcc stores the byte and clears the next one; after local 14 (two loop counters below the 16-byte
        # stack top) comes the scratch byte (+9d).
        compiler=BattleEffectCompiler(None,{})
        compiler.sources[None]=struct.pack('<2H',0,2)+bytes.fromhex('b401 b401 e60007 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=1)
        result=compiler.controller('wide',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='0',target='0')))
        effects=[effect for node in result['flow']['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if effect['op']=='set' and effect['path'][:2]==['battle_effects','wide'] and effect['path'][2] in ('locals','scratch')]
        self.assertEqual([(effect['path'][2:],effect['value']) for effect in effects],[(['locals','14'],7),(['scratch'],0)])
        compiler.sources[None]=struct.pack('<2H',0,2)+bytes.fromhex('b401 b401 e60107 8e')
        with self.assertRaises(ValueError):compiler.controller('wider',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='0',target='0')))

    def test_party_openings_run_together_in_their_own_pools(self):
        compiler=BattleEffectCompiler(None,{},clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources['party.base.0']=struct.pack('<H',24)+b'\0'*46+struct.pack('<H',50)+struct.pack('<2H',0,2)+bytes.fromhex('bcd8 01 80')
        compiler.sprites['party.base.0']=SimpleNamespace(frame=lambda number:None,frame_count=1)
        roots=[compiler.party_opening(0,slot,23) for slot in range(3)]
        self.assertEqual([root['flow']['id'] for root in roots],[f'battle.opening.{slot}.{slot}.23.-1.character.0' for slot in range(3)])
        self.assertEqual(len({root['actor'] for root in roots}),3)
        for slot,root in enumerate(roots):
            self.assertIn(dict(op='add',path=['battle_effects','_pool','opening.'+str(slot),'active'],value=1),root['flow']['enter'])
            self.assertNotIn(dict(op='set',path=['battle_effects','_voices','seen'],value=0),root['flow']['enter'])
        with self.assertRaises(ValueError):compiler.on_foot_action('party.base.0',0,0,23,-1)
        with self.assertRaises(ValueError):compiler.party_opening(0,3,23)

    def test_camera_space_debris_uses_the_view_frame_and_its_own_sound_stop(self):
        # c3 15 sets object flag 0x01000000 (800b4a00); f9 2d stores the literal
        # point (800b6930); bc 97 recentres at the battle offset (160,164).
        program=bytes.fromhex('c3 15 f9 2d 0a 00 bc 97 b0 72 ec 4e 72 8e')+struct.pack('<3h',-6,8,512)
        compiler=BattleEffectCompiler(None,{})
        compiler.sources[None]=struct.pack('<2H',0,2)+program
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=1)
        result=compiler.controller('debris',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='3',target='0'),sound=dict(kind='sprite_sound')))
        commands=[command for node in result['flow']['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        actor=result['actor']
        self.assertEqual([command for command in commands if command['type']=='actor.camera_space'],[dict(type='actor.camera_space',args=dict(actor=actor,enabled=True))])
        positions=[command['args']['position'] for command in commands if command['type']=='actor.position']
        self.assertEqual(positions,[dict(x=-6/64,y=-8/64,z=-8.0),dict(x=0,y=104/64,z=-8.0)])
        self.assertIn(dict(type='sound.stop',args=dict(asset='battle.sprite.114')),commands)
        self.assertEqual(result['flow']['end_commands'][0],dict(type='actor.camera_space',args=dict(actor=actor,enabled=False)))
        compiler=BattleEffectCompiler(None,{})
        compiler.sources[None]=struct.pack('<2H',0,2)+bytes.fromhex('f9 2d 03 00 8e')+struct.pack('<3h',0,0,512)
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=1)
        with self.assertRaisesRegex(ValueError,'absolute world'):
            compiler.controller('world',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='3',target='0')))

    @staticmethod
    def ribbon_sprite(palette_number=0,tile=(8,8),fill=None):
        # One streamed frame with one 4-bit tile, and a bank of two 16-colour palettes.
        frames=bytearray(struct.pack('<2H',1,4))+bytes([1,0,0,0,0,0])+struct.pack('<2H',4,0)+bytes([palette_number])+bytes(1)
        width,height=tile;frames+=struct.pack('<BBH',width,height,0)+bytes((x//2)%16*17 if fill is None else fill for y in range(height) for x in range(0,width,2))
        palette=struct.pack('<2H',2,0)+struct.pack('<32H',0,*[0x8000|index for index in range(1,16)],*[0x0400|index for index in range(16)])
        data=bytes(16)+bytes(frames)+palette
        return SimpleNamespace(prebacked=False,frame_count=1,data=data,frames=16,palette=16+len(frames),frame=lambda number:None,frame_aliases=())

    def test_ribbon_captures_its_swatch_and_follows_its_live_layer_bytes(self):
        # f9 3d (800b4edc, 4 bytes) captures the first tile; ec 01 (800b572c) starts the ribbon on the
        # window bytes; df to those bytes moves its layers; c3 02 (800b4d04) ends it.
        program=bytes.fromhex('cc 15 00 be 01 08 f9 3d 00 00 ec 01 80 df 81 01 c3 02 8e')+bytes(5)
        compiler=BattleEffectCompiler(None,{})
        compiler.disc=SimpleNamespace(file=lambda number:None)
        compiler._ribbon_samples=[0.0]*85
        compiler.sources['party.base.3']=struct.pack('<2H',0,2)+program
        compiler.sprites['party.base.3']=self.ribbon_sprite()
        result=compiler.controller('whip','party.base.3',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0],gravity=0),dict(context=dict(origin='3',target='0')),task_owner='actor.3')
        commands=[command for node in result['flow']['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type'].startswith('sprite.ribbon')]
        self.assertEqual([command['type'] for command in commands],['sprite.ribbon','sprite.ribbon.layer','sprite.ribbon.clear'])
        ribbon=commands[0]
        self.assertEqual(ribbon['args']['id'],'ribbon.actor.3');self.assertEqual(ribbon['args']['actor'],result['actor'])
        self.assertEqual(ribbon['args']['anchors'],[1,2,3,5,6]);self.assertEqual((ribbon['args']['blend'],ribbon['args']['color']),('mix',[1.875]*3+[0.5]))
        shared=['battle_effects','_shared','bytes']
        self.assertEqual(ribbon['args_from'],dict(width_byte=shared+['0'],layer_0=shared+['0'],layer_1=shared+['1']))
        texels=bytes.fromhex(ribbon['args']['texture']['rgba'])
        self.assertEqual(texels[:8],bytes(8))  # texels 0 and 1 (byte 0x00) use colour 0: transparent
        self.assertEqual(texels[8:16],bytes((255//31,0,0,255))*2)  # byte 0x11: entry 1 = 0x8001 for both nibbles
        self.assertEqual(commands[1]['args'],dict(id='ribbon.actor.3',layer=1,behind=True))
        self.assertIn(dict(type='sprite.ribbon.clear',args=dict(id='ribbon.actor.3')),result['flow']['end_commands'])
        # Palette 1 is read from the palette number's column (x = clut & 0x3f): entries 1-15 of palette 0
        # and entry 0 of palette 1. Those mix STP states, which a ribbon cannot draw in one blend.
        compiler=BattleEffectCompiler(None,{});compiler.sprites['b']=self.ribbon_sprite(palette_number=1,fill=0x1f)
        with self.assertRaisesRegex(ValueError,'mixes opaque'):compiler.ribbon_swatch('b',1)
        compiler.sprites['b']=self.ribbon_sprite(tile=(6,8))
        with self.assertRaisesRegex(ValueError,'outside its first tile'):compiler.ribbon_swatch('b',1)

    def test_ribbon_samples_are_the_retail_spline_rows(self):
        from asset_pipeline.xenogears_disc import XenogearsDisc
        import os
        if not os.path.exists('disc1.bin'):self.skipTest('owned disc not linked')
        with XenogearsDisc('disc1.bin') as disc:
            samples=BattleEffectCompiler(disc,{}).ribbon_samples(0.25)
        rows=[samples[index*5:index*5+5] for index in range(17)]
        self.assertEqual(rows[0],[1.0,0,0,0,0]);self.assertEqual(rows[16],[0,0,0,0,0.25])
        self.assertEqual([round(value*16384) for value in rows[8]],[0,2730,9557,4096,0])
        self.assertTrue(all(abs(sum(row)-1)<.001 for row in rows[:16]))

    def test_serial_attack_binds_live_target_without_recompiling_sprite_program(self):
        source=bytearray(68)
        struct.pack_into('<H',source,0,30)
        struct.pack_into('<H',source,60,64)
        struct.pack_into('<2H',source,64,0,2)
        source.extend(bytes.fromhex('bc80 bcc0 bc94 c201 a40c c307 8e'))
        geometry={str(slot):dict(extent_path=['battle_frames',str(slot),'frame_extent']) for slot in (0,1,3)}
        compiler=BattleEffectCompiler(None,geometry,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources['enemy.1.0']=bytes(source)
        compiler.sprites['enemy.1.0']=SimpleNamespace(frame=lambda number:None,frame_count=2)
        first=compiler.on_foot_action('enemy.1.0',3,0,29,0)
        count=len(compiler.catalog)
        second=compiler.on_foot_action('enemy.1.0',3,1,29,0)
        self.assertIs(first,second)
        self.assertEqual(len(compiler.catalog),count)
        self.assertEqual(len(compiler.roots),1)
        commands=[command for node in first['flow']['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertEqual(sum(command.get('args_from',{}).get('target')==['battle','attack_target_actor'] for command in commands),2)
        self.assertEqual(sum(command.get('args_from',{}).get('destination_from_actor')==['battle','attack_target_actor'] for command in commands),2)
        self.assertEqual(next(command for command in commands if command['type']=='actor.animation')['args_from']['actor'],['battle','attack_target_actor'])
        self.assertEqual(next(command for command in commands if command['type']=='camera.fit')['args_from']['actors'],['battle','attack_camera_actors'])
        extent_reads=[operation['value_path'] for node in first['flow']['nodes'].values() for edge in node['transitions'] for operation in edge.get('effects',[]) if operation['op']=='copy' and operation.get('value_path')==['battle','attack_target_extent']]
        self.assertEqual(len(extent_reads),1)
        program=dict(world=dict(battle=dict(reaction_requests={'0.12.3':{},'1.12.3':{}})),catalog=[])
        BattleCinematicCompiler.link_on_foot_queue(program,compiler,{(3,0,29,0):first,(3,1,29,0):second})
        self.assertEqual(len(program['catalog']),1)
        flow=program['catalog'][0]
        self.assertEqual(flow['when']['all'][0],dict(path=['battle','action_queue','requested'],op='gt',value_path=['battle','action_queue','completed']))
        self.assertEqual(len(flow['when']['all'][-1]['any']),2)
        self.assertTrue(all(len(branch['all'])==2 for branch in flow['when']['all'][-1]['any']))
        self.assertEqual(len(flow['nodes']['played']['transitions']),1)
        for target,edge in enumerate(flow['nodes']['target']['transitions']):
            self.assertEqual(edge['effects'][-1]['path'],first['request'])
            self.assertEqual(edge['when'],dict(path=['battle','action_queue','action','target_mask'],value=1<<target))
            bindings={tuple(operation['path']):operation for operation in edge['effects']}
            self.assertEqual(bindings[('battle','attack_target_actor')]['value'],str(target))
            self.assertEqual(bindings[('battle','attack_target_extent')]['value_path'],['battle_frames',str(target),'frame_extent'])
            self.assertEqual(bindings[('battle','attack_camera_actors')]['value'],{str(target):target})
            self.assertEqual(bindings[('battle','attack_reaction_keys')]['value'],{'12':f'{target}.12.3'})

    def test_serial_movement_shares_one_program_across_targets(self):
        data=bytearray(56)
        struct.pack_into('<H',data,6,48)
        struct.pack_into('<2H',data,48,0,2)
        data[52:]=bytes.fromhex('be01008e')
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources['party.base.0']=bytes(data)
        compiler.sprites['party.base.0']=SimpleNamespace(frame=lambda number:None,frame_count=2)
        roots=[compiler.on_foot_action('party.base.0',0,target,2,0,movement=True,destination_path=['battle','movement_goal'],profile=0) for target in (3,4)]
        actions={str(target):dict(effects=[dict(op='add',path=root['request'],value=1)]) for target,root in zip((3,4),roots)}
        compiler.link_timelines()
        program=dict(catalog=compiler.catalog,world={},actions=actions)
        compiler.finalize(program,compact_identifiers=False)
        retained=[flow for flow in program['catalog'] if flow['id'] in compiler.roots]
        self.assertEqual(len(retained),1)
        self.assertEqual(program['actions']['3'],program['actions']['4'])
        self.assertEqual(sum(flow['id'].endswith('.pool_release') for flow in program['catalog']),1)
        self.assertEqual(set(compiler.world)-{'_voices','_pool','_owners'},{retained[0]['id']})

    def test_event_walk_counts_cycles_and_stops_on_its_own_distance_task(self):
        data=bytearray(56)
        struct.pack_into('<H',data,6,48)
        struct.pack_into('<2H',data,48,0,2)
        data[52:]=bytes.fromhex('be010082')
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources['party.base.0']=bytes(data)
        compiler.sprites['party.base.0']=SimpleNamespace(frame=lambda number:None,frame_count=2)
        native=compiler.on_foot_action('party.base.0',0,3,2,0,movement=True,destination_path=['battle','movement_goal'],profile=0)
        event=compiler.on_foot_action('party.base.0',0,3,2,0,movement=True,destination_path=['battle','movement_goal'],profile=0,event_travel=True)
        self.assertNotEqual(native['request'],event['request'])
        identifier=event['request'][1];flow=event['flow']
        self.assertEqual(compiler.world[identifier]['cycles'],0)
        self.assertIn(dict(op='set',path=['battle_effects',identifier,'cycles'],value=0),flow['enter'])
        cycle=[edge for node in flow['nodes'].values() for edge in node['transitions'] if dict(op='add',path=['battle_effects',identifier,'cycles'],value=1) in edge.get('effects',[])]
        self.assertEqual(len(cycle),1)
        # 801e95b0 restores the standing animation only: no snap to the target registers.
        self.assertFalse(any(command['type']=='actor.position' for command in flow['end_commands']))
        self.assertTrue(any(command['type']=='actor.position' for command in native['flow']['end_commands']))
        compiler.link_timelines()
        waits={monitor['id']:command['args'] for monitor in compiler.catalog if monitor['id'].endswith('.approach') for node in monitor['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.distance_wait'}
        self.assertEqual(waits[identifier+'.approach']['radius'],8/64)
        self.assertNotIn('axes',waits[identifier+'.approach'])
        self.assertEqual(waits[native['request'][1]+'.approach']['axes'],'xz')
        with self.assertRaisesRegex(ValueError,'walk'):compiler.on_foot_action('party.base.0',0,3,3,0,movement=True,destination_path=['battle','movement_goal'],profile=0,event_travel=True)

    def test_serial_target_camera_programs_do_not_merge(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('c307 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        for target in (3,4):
            identifier=f'battle.playback.0.{target}.0.0'
            root=compiler.controller(identifier,None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(pool_group='attack',camera_mode='fit',context=dict(origin='0',target=target)))
            root['flow']['enter_commands']=root['enter_commands']
            compiler.roots.append(identifier)
        compiler.link_timelines()
        program=dict(catalog=compiler.catalog,world={})
        compiler.finalize(program,compact_identifiers=False)
        self.assertEqual(sum(flow['id'] in compiler.roots for flow in program['catalog']),2)
        cameras=[command['args']['actors'] for flow in program['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='camera.fit']
        self.assertEqual(cameras,[{'3':3},{'4':4}])

    def test_interruptible_reactions_keep_independent_request_envelopes(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        for target in (3,4):
            identifier=f'battle.reaction.0.{target}.12.0'
            root=compiler.controller(identifier,None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(pool_group='reaction.0',context=dict(origin='0',target=target)))
            root['flow']['enter_commands']=root['enter_commands']
            compiler.roots.append(identifier)
        compiler.link_timelines()
        program=dict(catalog=compiler.catalog,world={})
        compiler.finalize(program,compact_identifiers=False)
        self.assertEqual(sum(flow['id'] in compiler.roots for flow in program['catalog']),2)

    def test_group_camera_uses_the_live_packet_recipient_binding(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('c365 c367 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        path=['battle','items','camera_actors']
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(camera_mode='fit',camera_actors_path=path))
        compiler.roots=['effect'];compiler.link_timelines()
        flow=next(flow for flow in compiler.catalog if flow['id']=='effect')
        camera=next(command for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='camera.fit')
        self.assertEqual(camera['args_from'],dict(actors=path))
        self.assertNotIn('actors',camera['args'])
        self.assertTrue(camera['args']['allow_empty'])
        with self.assertRaisesRegex(ValueError,'live recipient path'):
            compiler.controller('unbound',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(camera_mode='fit'))

    def test_target_camera_wait_remains_a_live_source_clock_barrier(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('c307 c367 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(camera_mode='fit',context=dict(target=3)))
        compiler.roots=['effect'];compiler.link_timelines()
        flow=next(flow for flow in compiler.catalog if flow['id']=='effect')
        commands=[command for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        camera=next(command for command in commands if command['type']=='camera.fit')
        self.assertEqual(camera['args']['actors'],{'3':3})
        wait=next(command for command in commands if command['type']=='camera.wait')
        self.assertTrue(wait['await'])
        self.assertEqual(wait['args'],dict(components=['eye','target'],fit_tolerance=4/64,clock='actors'))
        self.assertFalse(any(effect.get('path')==['presentation','actor_tick'] for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[])), 'Completion must observe the renderer clock rather than assign a transport timestamp.')
        self.assertTrue(any(edge.get('action')=='event.complete' for node in flow['nodes'].values() for edge in node['transitions']))
        with self.assertRaisesRegex(ValueError,'explicit source slot'):
            compiler.controller('unbound',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        with self.assertRaisesRegex(ValueError,'verified fitting mode'):
            compiler.controller('locked',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3')))

    def test_ability_effect_selectors_are_bounded_before_disc_access(self):
        compiler=BattleEffectCompiler(None)
        for bank in ('ability.-1','ability.512','ability.invalid'):
            with self.subTest(bank=bank),self.assertRaises(ValueError):compiler.source(bank)

    def test_player_queue_requires_a_death_program_for_its_target(self):
        program=dict(world=dict(battle=dict(deaths={})))
        with self.assertRaisesRegex(ValueError,'linked enemy death'):
            BattleCinematicCompiler.link_on_foot_queue(program,None,{(0,3,0,0):{}})

    def test_party_death_keeps_its_own_clock_and_voice_without_camera_registers(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        request=compiler.party_death(0,0,dict(voice_tick=5,voice_sample=34,voice_enabled=True))
        self.assertEqual(request['flow']['id'],'battle.party_death.0.character.0')
        self.assertNotIn('camera_ratio',compiler.world['battle.party_death.0.character.0'])
        self.assertIn(('sprite_sound',34,'sound/battle.sprite.34'),compiler.audio_requests)

    def test_enemy_queue_requires_a_party_death_program_for_its_target(self):
        program=dict(world=dict(battle=dict(deaths={})))
        with self.assertRaisesRegex(ValueError,'linked party death'):
            BattleCinematicCompiler.link_on_foot_queue(program,None,{(3,0,31,0):{}})

    def test_mountain_death_retires_body_without_restoring_idle(self):
        data=bytearray(56);struct.pack_into('<H',data,44,48);struct.pack_into('<H',data,26,48)
        struct.pack_into('<2H',data,48,0,2);data[52:]=bytes.fromhex('be01008e')
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources['enemy.1.0']=bytes(data);compiler.sprites['enemy.1.0']=SimpleNamespace(frame=lambda number:None,frame_count=2)
        death=compiler.on_foot_action('enemy.1.0',3,0,21,0,reaction=True)
        commands=death['flow']['end_commands']
        self.assertEqual([command['args']['visible'] for command in commands if command['type']=='actor.visible' and command['args']['actor']=='3'],[False])
        self.assertFalse(any(command['type']=='actor.animation' and command['args']['actor']=='3' for command in commands))
        hit=compiler.on_foot_action('enemy.1.0',3,0,12,0,reaction=True)
        self.assertIn(dict(type='actor.animation',args=dict(actor='3',name='idle')),hit['flow']['end_commands'])
        self.assertEqual([command['args']['visible'] for command in hit['flow']['end_commands'] if command['type']=='actor.visible' and command['args']['actor']=='3'],[True])
        compiler.sources['party.base.0']=bytes(data)
        with self.assertRaisesRegex(ValueError,'Unverified on-foot'):
            compiler.on_foot_action('party.base.0',0,3,21,0,reaction=True)

    def test_gear_effect_entry_retains_its_attachment_contract(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<2H',1,4)+struct.pack('<3H',0x500,4,0)+bytes.fromhex('8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        record=dict(animation=0,auxiliary_bundle=False,scale=256,bone=0,offset=[0,0,0],flags=0,placement=0,absolute_yaw=False,yaw=0)
        request=compiler.compile('gear.effect',dict(record=record,actor='0'),SimpleNamespace(scale=1))
        self.assertEqual(request,['battle_effects','gear.effect','requested'])
        self.assertEqual([command['args']['node'] for command in compiler.catalog[0]['enter_commands'] if command['type']=='actor.attach' and 'node' in command['args']],['Gear'])

    def test_gear_effect_uses_live_target_form_for_its_original_basis(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<2H',1,4)+struct.pack('<3H',0x500,4,0)+bytes.fromhex('8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        record=dict(animation=0,auxiliary_bundle=False,scale=256,bone=0,offset=[0,-64,0],flags=0,placement=128,absolute_yaw=False,yaw=0)
        compiler.compile('gear.effect',dict(record=record,actor='3',context=dict(target='0')),SimpleNamespace(scale=1))
        transitions=compiler.catalog[0]['nodes']['placement']['transitions']
        self.assertEqual(transitions[0]['when'],dict(path=['battle_slots','0','mounted'],value=True))
        self.assertEqual(transitions[0]['commands'][0]['args']['target'],'0')
        self.assertEqual(transitions[1]['commands'][0]['args']['target'],'3')
        self.assertEqual(transitions[1]['commands'][0]['args']['position_actor'],'0')

    def test_nested_reaction_compilation_preserves_parent_pool_ordinals(self):
        compiler=BattleEffectCompiler(None,{'0':{},'3':{'drawing_bank':'enemy.11.0'}},clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        data=bytearray(struct.pack('<3H',0x500,4,0)+bytes.fromhex('e30a00 bd00 8e')+bytes(4)+struct.pack('<3H',0,4,0)+bytes.fromhex('8e'))
        compiler.sources['enemy.11.0']=bytes(data)
        compiler.sources['party.base.0']=bytes(data)
        compiler.sources[None]=struct.pack('<2H',1,4)+struct.pack('<3H',0x500,4,0)+bytes.fromhex('8e')
        for bank in compiler.sources:compiler.sprites[bank]=SimpleNamespace(frame=lambda number:None,frame_count=1)
        root=compiler.controller('attack','enemy.11.0',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(pool_group='attack',camera_mode='fit',context=dict(origin='3',target='0'),target_path=['battle','attack_target_actor']))
        child=next(flow for flow in compiler.catalog if flow['id'].startswith('attack.child.'))
        self.assertNotEqual(child['enter_commands'][0]['args']['actor'],root['actor'])

    def test_child_retains_parent_drawing_bank_with_independent_code(self):
        compiler=BattleEffectCompiler(None)
        data=bytearray(26);struct.pack_into('<3H',data,0,0x500,4,0);data[6:10]=bytes.fromhex('e00900 8e');struct.pack_into('<3H',data,16,0,4,0);data[22:26]=bytes.fromhex('be0100 8e')
        compiler.sources['aux']=bytes(data);compiler.sources[None]=bytes(data);common=[];aux=[]
        compiler.sprites['aux']=SimpleNamespace(frame=aux.append);compiler.sprites[None]=SimpleNamespace(frame=common.append)
        compiler.controller('effect','aux',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(common,[1]);self.assertEqual(aux,[])

    def test_target_drawing_replacement_uses_enemy_bank_and_static_recipient(self):
        compiler=BattleEffectCompiler(None,{'0':{'rig':'weltall'},'4':{'drawing_bank':'enemy.11.0'}},clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        data=struct.pack('<3H',0x500,4,0)+bytes.fromhex('e30a00 8e')+bytes(6)+struct.pack('<3H',0,4,0)+bytes.fromhex('8e')
        compiler.sources['ability']=data;compiler.sources['enemy.11.0']=data
        compiler.sources[None]=struct.pack('<2H',1,4)+struct.pack('<3H',0x500,4,0)+bytes.fromhex('8e')
        for bank in compiler.sources:compiler.sprites[bank]=SimpleNamespace(frame=lambda number:None,frame_count=1)
        root=compiler.controller('attack','ability',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(pool_group='attack',camera_mode='fit',context=dict(origin='0',target='4')))
        replacement=next(root for root in compiler.action_roots.values() if root['flow']['id'].startswith('battle.reaction.4.'))
        self.assertEqual(replacement['enter_commands'][0]['args']['target'],'4')
        branches=[edge for node in root['flow']['nodes'].values() for edge in node['transitions'] if edge.get('when')]
        self.assertIn({'all':[dict(path=['battle_slots','4','mounted'],value=False)]},[edge['when'] for edge in branches])
        self.assertFalse(any('character_id' in repr(edge) for edge in branches))

    def test_directional_frame_tables_keep_every_view_and_table_cursor(self):
        compiler=BattleEffectCompiler(None)
        data=bytearray(56);struct.pack_into('<7H',data,0,2,54,12,18,24,30,36)
        for view in range(5):struct.pack_into('<2H',data,16+view*8,view+1|((view%2)<<9),view+10)
        # Put the program after the independent directional table payload.
        data.extend(bytes.fromhex('10 00 b300 10 8e'))
        compiler.sources[None]=bytes(data);frames=[];compiler.sprites[None]=SimpleNamespace(frame=lambda number:frames.append(number),frame_count=32)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        samples=list(compiler.frame_styles[None].values())
        self.assertEqual([[sample['frame'] for sample in row] for row in samples],[[1,2,3,4,5],[2,3,4,5,6],[10,11,12,13,14]])
        self.assertEqual([sample['flip_x'] for sample in samples[0]],[False,True,False,True,False])
        self.assertIn(None,compiler.directional_banks)

    def test_frame_steps_past_the_bank_keep_the_last_drawing(self):
        # Retail 800c122c/800c128c step the u16 frame without a bound; 8001dae8 composes nothing past the bank.
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('be0100 00 00 20 20 8e');frames=[]
        compiler.sprites[None]=SimpleNamespace(frame=frames.append,frame_count=2)
        root=compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        names=[command['args']['name'] for node in root['flow']['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.animation']
        self.assertEqual(frames,[1,2,2,1]);self.assertEqual(names,['frame.1','frame.2','frame.2','frame.1'])

    def test_approach_callback_interrupts_a_native_hold_loop(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('bcc0 fb080008 31 e1ffff 8b8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='0'),damage_display_path=['battle','display','requested']))
        compiler.roots=['effect'];compiler.link_timelines()
        self.assertEqual({flow['id'] for flow in compiler.catalog},{'effect','effect.approach'})
        root=next(flow for flow in compiler.catalog if flow['id']=='effect')
        callback=compiler.interruptions['effect'][0]['entry']
        self.assertTrue(root['cancel_wait_on_end'])
        self.assertEqual(len(root['interrupts']),1)
        self.assertEqual(root['interrupts'][0]['to'],callback)
        self.assertFalse(any('cancel_wait' in edge for node in root['nodes'].values() for edge in node['transitions']))
        monitor=next(flow for flow in compiler.catalog if flow['id']=='effect.approach')
        self.assertEqual(monitor['nodes']['wait']['transitions'][0]['commands'][0]['args']['radius'],.25)

    def test_a_spent_approach_callback_can_arm_the_next_one(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('bcc0 fb080008 31 e1ffff fb080010 31 e1ffff 8b8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='0'),damage_display_path=['battle','display','requested']))
        compiler.roots=['effect'];compiler.link_timelines()
        self.assertEqual({flow['id'] for flow in compiler.catalog},{'effect','effect.approach','effect.approach.2'})
        root=next(flow for flow in compiler.catalog if flow['id']=='effect')
        first,second=compiler.interruptions['effect']
        self.assertEqual([edge['to'] for edge in root['interrupts']],[first['entry'],second['entry']])
        self.assertEqual([edge['when']['all'][0]['value'] for edge in root['interrupts']],[1,2])
        monitor=next(flow for flow in compiler.catalog if flow['id']=='effect.approach.2')
        self.assertEqual(monitor['when']['all'][0]['value'],2)
        self.assertEqual(monitor['nodes']['wait']['transitions'][0]['commands'][0]['args']['radius'],.5)

    def test_a_loop_counted_by_a_random_local_is_unrolled_to_its_largest_count(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        # b8 01: one local; e5 00 03: random 0..2 into it; c8 b4 00: push it; 31 / e4: count the body down.
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b801 e50003 c8b400 31 e4ffff 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='0')))
        flow=next(flow for flow in compiler.catalog if flow['id']=='effect')
        counter=['battle_effects','effect','locals','14']
        exits=[edge for node in flow['nodes'].values() for edge in node['transitions'] if edge.get('when')==dict(path=counter,value=0)]
        self.assertEqual(len(exits),2)
        self.assertEqual(len({edge['to'] for edge in exits}),1)
        self.assertEqual(flow['nodes'][exits[0]['to']]['transitions'][0]['end'],'complete')
        self.assertTrue(any(effect==dict(op='copy',path=counter,value_path=['battle_effects','effect','scratch']) for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[])))

    def test_a_random_local_scales_the_sprite_at_run_time(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        # e5 00 c8: random 0..199 into local 15; c8 e7 00: scale += (local | wait-counter byte 0 << 8) * 2.
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b801 e500c8 c8e700 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='0')))
        flow=next(flow for flow in compiler.catalog if flow['id']=='effect')
        own=['battle_effects','effect']
        edge=next(edge for node in flow['nodes'].values() for edge in node['transitions'] if any(command.get('args_from',{}).get('scale') for command in edge.get('commands',[])))
        self.assertEqual(edge['commands'][0]['args_from'],dict(scale=own+['display_scale']))
        self.assertIn(dict(op='set',path=own+['scale_word'],value=8192),edge['effects'])
        self.assertIn(dict(op='math',path=own+['scale_word'],operator='add',value_path=own+['move_operand'],bits=16,signed=True),edge['effects'])

    def test_target_drawing_subgroups_place_and_aim_a_sprite(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('bc88 bcc9 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='3',origin='0')))
        flow=next(flow for flow in compiler.catalog if flow['id']=='effect')
        commands=[command for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type'] in ('actor.attach','actor.motion')]
        self.assertEqual((commands[0]['type'],commands[0]['args']['target'],commands[0]['args']['target_drawing_anchor']),('actor.attach','3',2))
        self.assertEqual((commands[1]['type'],commands[1]['args']['destination_from_actor'],commands[1]['args']['destination_drawing_anchor']),('actor.motion','3',1))

    def test_looping_travel_restarts_drawings_until_planar_overshoot(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('a050 31 82')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        root=compiler.controller('travel',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(looping_travel=True))
        compiler.roots=['travel'];compiler.link_timelines()
        monitor=next(flow for flow in compiler.catalog if flow['id']=='travel.approach')
        args=monitor['nodes']['wait']['transitions'][0]['commands'][0]['args']
        self.assertEqual((args['axes'],args['radius'],args['comparison'],args['or_increasing']),('xz',0,'lt',True))
        flow=next(flow for flow in compiler.catalog if flow['id']=='travel')
        self.assertIn(dict(op='set',path=['battle_effects','travel','approach_watch'],value=1),flow['enter'])
        interruption=compiler.interruptions['travel'][0]
        self.assertEqual(flow['nodes'][interruption['entry']]['transitions'][0]['end'],'complete')
        self.assertTrue(any(edge.get('to')=='1' for node in flow['nodes'].values() for edge in node['transitions']))
        self.assertEqual(flow['interrupts'][0]['to'],interruption['entry'])

    def test_common_child_uses_the_common_bundle(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources['enemy']=struct.pack('<3H',0,4,0)+bytes.fromhex('bd00 31 8e')
        compiler.sources[None]=struct.pack('<2H',1,4)+struct.pack('<3H',0x500,4,0)+bytes.fromhex('8e')
        compiler.sprites['enemy']=compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect','enemy',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual([actor['effect_asset'] for actor in compiler.actors],['battle-effect.enemy','battle-effect.None'])
        compiler.sources['enemy']=struct.pack('<3H',0,4,0)+bytes.fromhex('bd01 8e')
        with self.assertRaisesRegex(ValueError,'Missing common battle sprite child'):
            compiler.controller('invalid','enemy',0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})

    def test_damage_display_requires_the_native_battle_request_path(self):
        for context in ({}, {'damage_display_path':['battle','display','requested']}):
            compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('8b 8e')
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            if not context:
                with self.assertRaisesRegex(ValueError,'damage display host'):
                    compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),context)
            else:
                compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),context)
                effects=[effect for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[])]
                self.assertIn(dict(op='add',path=context['damage_display_path'],value=1),effects)

    def test_packed_frame_flips_survive_increment_and_clear_on_a_new_frame(self):
        compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('be0102 01 20 be0300 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=511)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        names=[command['args']['name'] for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.animation']
        self.assertEqual(names,['frame.1.flip1','frame.2.flip1','frame.1.flip1','frame.3'])
        self.assertEqual(compiler.frame_styles[None],{'frame.1.flip1':dict(frame=1,ticks=1,flip_x=True,flip_y=False),'frame.2.flip1':dict(frame=2,ticks=1,flip_x=True,flip_y=False)})

    def test_scale_deltas_double_and_wrap_like_source_shorts(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('e7ffff e70100 e9ff7f ea0080 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=511)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        commands=[command['args'] for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='sprite.style']
        self.assertEqual([command['scale'] for command in commands if 'scale' in command],[8190/4096,2])
        self.assertEqual([command['scale_x_delta'] for command in commands if 'scale_x_delta' in command],[-2/4096])
        self.assertEqual([command['scale_y_delta'] for command in commands if 'scale_y_delta' in command],[0])

    def test_rectangle_tasks_ignore_transform_block_operations(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x4100,4,0)+bytes.fromhex('cf0010 e9ffff eaffff b500 e70080 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=511)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        commands=[command for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertFalse(any(command['type']=='sprite.style' for command in commands))

    def test_gpu_refresh_keeps_the_current_native_frame_without_admitting_subgroups(self):
        compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('be0700 93 20 8e')
        frames=[];compiler.sprites[None]=SimpleNamespace(frame=lambda number:frames.append(number),frame_count=511)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(frames,[7,6])
        compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('cf0002 93 8e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None,frame_count=511)
        with self.assertRaisesRegex(ValueError,'subgroup rotation'):compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})

    def test_child_render_mode_can_inherit_its_parent(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('e00400 31 8e')+struct.pack('<3H',0x300,4,0)+bytes.fromhex('8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual([actor['effect_asset'] for actor in compiler.actors],['battle-effect.None','battle-effect.None'])

    def test_subgroup_origin_uses_the_parent_sprite(self):
        for mode,attachments in ((5,2),(4,1)):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<3H',mode<<8,4,0)+bytes.fromhex('e00400 31 8e')+struct.pack('<3H',0x500,4,0)+bytes.fromhex('bc07 8e')
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
            child=compiler.catalog[1]
            commands=child['enter_commands']+[command for node in child['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
            snaps=[command for command in commands if command['type']=='actor.attach']
            self.assertEqual(len(snaps),attachments)
            self.assertTrue(all(command['args']['target']=='1000' and command['args']['follow'] is False for command in snaps))

    def test_source_sound_banks_and_external_locals_survive_calls(self):
        code=bytes.fromhex('cc2000 df810a b901 b040 e20400 8e c8b981 e84f81 85').ljust(34,b'\x00')
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+code
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(sound=dict(kind='character_sound',character=0)))
        commands=[command for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='sound.play']
        self.assertEqual([command['args']['asset'] for command in commands],['character.0.1','battle.sprite.64','character.0.10','character.0.10'])
        self.assertEqual([command['args']['channel'] for command in commands],[-1,-1,-1,7])
        self.assertTrue(all(command['args']['channels']==list(range(7)) for command in commands[:3]))
        self.assertNotIn('channels',commands[-1]['args'])
        self.assertEqual(compiler.audio_requests,{('character_sound',1,'sound/character.0.1'),('character_sound',10,'sound/character.0.10'),('sprite_sound',64,'sound/battle.sprite.64')})

    def test_wide_byte_store_clears_the_following_byte_in_its_own_frame_or_window(self):
        # e6 (kernel 80020dcc) stores its byte where 8001fba4 resolves the selector, then clears the next byte.
        def effects(code,length):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code).ljust(length,b'\x00')
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
            return compiler,[effect for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if effect['op']=='set' and effect['value'] in (0,7)]
        compiler,stored=effects('b803 e60007 8e',8)
        self.assertEqual(stored[-2:],[dict(op='set',path=['battle_effects','effect','locals','13'],value=7),dict(op='set',path=['battle_effects','effect','locals','14'],value=0)])
        compiler,stored=effects('cc2000 e68107 8e',36)
        self.assertEqual(compiler.world['_shared']['bytes'],[0,0])
        self.assertEqual(stored[-2:],[dict(op='set',path=['battle_effects','_shared','bytes','0'],value=7),dict(op='set',path=['battle_effects','_shared','bytes','1'],value=0)])
        with self.assertRaisesRegex(ValueError,'Missing shared sprite local window'):effects('cc2000 e68107 8e',34)

    def test_indexed_axis_scale_reads_a_halfword_local_and_adds_twice_it_at_run_time(self):
        # c8 e9 passes the local's address (800c1fc8); 80021374 reads its halfword and adds twice it to the x scale.
        def compile(code):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code)
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
            return compiler
        compiler=compile('b803 e60010 c8e900 8e')
        edge=next(edge for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if 'scale_x_delta' in command.get('args_from',{}))
        own=['battle_effects','effect']
        self.assertEqual(edge['effects'][0],dict(op='set',path=own+['move_operand'],value=0))
        self.assertIn(dict(op='math',path=own+['move_operand'],operator='add',value_path=own+['locals','13'],bits=32,signed=True),edge['effects'])
        self.assertIn(dict(op='math',path=own+['move_operand'],operator='add',value=2*4096,bits=16,signed=True),edge['effects'])
        self.assertEqual(edge['effects'][-1],dict(op='copy',path=own+['axis_scale_delta'],value_path=own+['move_operand'],scale=1/4096,offset=-2.0))
        with self.assertRaisesRegex(ValueError,'live sprite axis scale|read as a fixed scale'):compile('b803 e60010 c8e900 e90400 8e')
        compile('b803 e60010 c8e900 b502 e90400 8e')
        with self.assertRaisesRegex(ValueError,'indexed sprite axis scale operand'):compile('b802 df0010 c8e900 8e')

    def test_calls_do_not_reuse_the_callers_stack_local(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b801 e20400 8e c8a000 85')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        with self.assertRaisesRegex(ValueError,'Untranslated indexed battle effect operation'):
            compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})

    def test_shared_sprite_subroutine_returns_to_its_caller(self):
        # The first call skips over the caller's finish instruction. Its body
        # jumps over an invalid instruction, displays a frame, then returns.
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('e20400 8e e10400 ff be0100 85')
        frames=[]
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:frames.append(number))
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(frames,[1])
        self.assertTrue(any(edge.get('end')=='complete' for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions']))

    def test_cycle_branch_ends_a_one_cycle_program_at_its_callback(self):
        # Intro call, loop call, then d4 back to the loop call (as Bart's item preparation).
        program=struct.pack('<3H',0x500,4,0)+bytes.fromhex('e20900 e20a00 d4fdff be0100 85 be0200 85')
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=program
        frames=[]
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:frames.append(number))
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(one_cycle=True))
        self.assertEqual(frames,[1,2])
        self.assertTrue(any(edge.get('end')=='complete' for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions']))
        for code,context in ((program,{}),(program[:12]+bytes.fromhex('d40300')+program[15:],dict(one_cycle=True)),(program[:12]+bytes.fromhex('d4feff')+program[15:],dict(one_cycle=True)),(program[:6]+bytes.fromhex('e20300 d4fdff'),dict(one_cycle=True)),(program[:6]+bytes.fromhex('be0100 d4fd'),dict(one_cycle=True))):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=code
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            with self.assertRaisesRegex(ValueError,'battle sprite cycle branch'):
                compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),context)

    def test_invalid_sprite_calls_fail_conversion(self):
        for code,message in (('85','return stack underflow'),('e20000','call stack overflow'),('e10000','Unbounded battle effect program')):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code)
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            with self.assertRaisesRegex(ValueError,message):
                compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})

    def test_indexed_vertical_velocity_reads_its_local_as_the_literal_form_reads_its_byte(self):
        # b8 01 allocates a local, e5 00 0a randomises it, c8 a1 00 is A1 with that local as operand.
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b801 e5000a c8a100 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        result=compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        edges=[edge for node in result['flow']['nodes'].values() for edge in node['transitions']]
        edge=next(edge for edge in edges if any('velocity_y' in command.get('args_from',{}) for command in edge.get('commands',[])))
        command=next(command for command in edge['commands'] if 'velocity_y' in command.get('args_from',{}))
        self.assertEqual(command,dict(type='actor.motion',args=dict(actor=command['args']['actor'],integration='explicit'),args_from=dict(velocity_y=['battle_effects','effect','vertical_speed'])))
        scaled=edge['effects'][-1]
        self.assertEqual((scaled['op'],scaled['path'],scaled['value_path']),('copy',['battle_effects','effect','vertical_speed'],['battle_effects','effect','move_operand']))
        # The literal A1 gives -value*8192*60/(65536*64) per second for its signed byte.
        self.assertAlmostEqual(scaled['scale'],-8192*60/(65536*64))
        self.assertEqual(edge['effects'][-2],dict(op='math',path=['battle_effects','effect','move_operand'],operator='bit_and',value=255,bits=8,signed=True))
        self.assertEqual(compiler.world['effect']['vertical_speed'],0.0)

    def test_a_local_read_before_the_task_writes_it_is_assumed_zero_and_recorded(self):
        # Battle 79:0 guest Gear death drawing (resident bank 0x77d): b8 02 c8 a0 00 e5 00 64. A0 takes the
        # reserved local before e5 writes it; task objects are malloc'd (800233a4) and never cleared there, so the
        # original byte is undetermined. The documented assumption compiles it as 0 and records the read.
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b802 c8a000 e50064 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(len(compiler.assumed_residue),1)
        (owner,program,local),=compiler.assumed_residue
        self.assertEqual(local,14)
        sets=[effect for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if effect.get('path',[])[-1:]==['move_operand'] and effect.get('op')=='set']
        self.assertIn(0,[effect['value'] for effect in sets])

    def test_local_stack_operand_is_signed(self):
        # Retail 80021494 subtracts the signed B8 operand: b8 fe releases the two locals b8 02 reserved.
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b802 b8fe 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        for code,message in (('b8ff','local stack underflow'),('b811','local stack overflow')):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code+' 8e')
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            with self.assertRaisesRegex(ValueError,message):
                compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})

    def test_x_and_y_angle_steps_read_signed_sixteenths_without_the_mirror_bit(self):
        # Kernel 80021518 (B6) and 80021544 (B7) add the signed byte <<4 to the X or Y angle; literal and indexed.
        for code,axis,sign in (('b6f0','x',-1),('b710','y',1),('b801 e5000a c8b600','x',-1),('b801 e5000a c8b700','y',1)):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code+' 8e')
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            result=compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
            edges=[edge for node in result['flow']['nodes'].values() for edge in node['transitions']]
            edge=next(edge for edge in edges if any('angle_'+axis+'_delta' in command.get('args_from',{}) for command in edge.get('commands',[])))
            command=next(command for command in edge['commands'] if command['type']=='sprite.style')
            self.assertNotIn('mirror_angle',command['args'])
            self.assertEqual(command['args_from'],{'angle_'+axis+'_delta':['battle_effects','effect','rotation',axis]})
            self.assertAlmostEqual(edge['effects'][-1]['scale'],sign*math.tau/256)
            self.assertEqual(edge['effects'][-2],dict(op='math',path=['battle_effects','effect','move_operand'],operator='bit_and',value=255,bits=8,signed=True))

    def test_indexed_speed_requires_an_allocated_supported_local(self):
        for code in ('c8a000', 'b801 c8a001', 'b801 c8a300'):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code+' 8e')
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            with self.assertRaisesRegex(ValueError,'Untranslated indexed battle effect operation'):
                compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})

    def test_average_transparency_survives_later_tint_changes(self):
        data=struct.pack('<3H',0x500,4,0)+bytes.fromhex('ba01 f1808080 30 f2ff0000 30 ba00 8e')
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=data
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('smoke',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        colors=[command['args']['color'] for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='sprite.style' and 'color' in command['args']]
        self.assertEqual([color[3] for color in colors],[0.5,0.5,0.5,1.0])

    def test_bounded_child_loop_becomes_three_independent_native_flows(self):
        # Parent repeats a child spawn three times; the child shows frame1.
        data=struct.pack('<3H',0x500,4,0)+bytes.fromhex('b402 e00700 31 e4fcff 8e')+struct.pack('<3H',0x500,4,0)+bytes.fromhex('be0100 8e')
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=data
        frames=[]
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:frames.append(number))
        root=compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(len(compiler.catalog),4)
        self.assertEqual(len(compiler.actors),4)
        self.assertEqual(frames,[1,1,1])
        self.assertEqual(root['request'],['battle_effects','effect','requested'])
        for flow in compiler.catalog:
            self.assertEqual(flow['enter'][-1],dict(op='add',path=['presentation','effects_active'],value=1))
            self.assertEqual(flow['on_end'][-1],dict(op='add',path=['presentation','effects_active'],value=-1))
            self.assertTrue(any(edge.get('end')=='complete' for node in flow['nodes'].values() for edge in node['transitions']))
        compiler.roots=['effect']
        compiler.link_timelines()
        self.assertEqual(len(compiler.catalog),1)
        commands=[command for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertEqual(sum(command['type']=='actor.animation' for command in commands),3)
        self.assertFalse(any(command['type'].startswith('compiler.') for command in commands))

        pooled=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        pooled.sources[None]=data;pooled.sprites[None]=SimpleNamespace(frame=lambda number:None)
        pooled.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(origin='0')))
        pooled.roots=['effect'];pooled.link_timelines()
        self.assertEqual([flow['id'] for flow in pooled.catalog],['effect','effect.pool_release'])
        self.assertEqual(len(pooled.actors),4)
        self.assertEqual(sum(command['type']=='actor.animation' for node in pooled.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])),3)
        self.assertFalse(any('.child.' in flow['id'] for flow in pooled.catalog))

    def test_same_instant_literal_styles_coalesce_without_crossing_motion_or_bound_reads(self):
        compiler=BattleEffectCompiler(None)
        compiler.world={'effect':dict(requested=0,running=0,completed=0,angle=0)}
        compiler.roots=['effect']
        commands=[dict(type='sprite.style',args=dict(actor='1000',color=[1,0,0,1])),
                  dict(type='sprite.style',args=dict(actor='1000',scale=10)),
                  dict(type='sprite.style',args=dict(actor='1000',blend='add',color=[1,1,0,1])),
                  dict(type='actor.motion',args=dict(actor='1000',velocity=[1,0,0])),
                  dict(type='sprite.style',args=dict(actor='1000',align_velocity=True)),
                  dict(type='sprite.style',args=dict(actor='1000'),args_from=dict(angle=['battle_effects','effect','angle']))]
        compiler.catalog=[dict(id='effect',entry='first',enter=[],on_end=[],nodes={'first':dict(transitions=[dict(automatic=True,commands=commands,end='complete')])})]
        compiler.link_timelines()
        result=compiler.catalog[0]['nodes']['0']['transitions'][0]['commands']
        self.assertEqual(len(result),4)
        self.assertEqual(result[0]['args'],dict(actor='1000',color=[1,1,0,1],scale=10,blend='add'))
        self.assertEqual(result[1:],commands[3:])

    def test_snapshots_exist_only_for_later_overlapping_writes(self):
        for overwrite in (False,True):
            compiler=BattleEffectCompiler(None)
            path=['battle_effects','effect','point']
            compiler.world={'effect':dict(requested=0,running=0,completed=0,point={'x':0},unused=123)}
            compiler.roots=['effect']
            compiler.catalog=[dict(id='effect',entry='first',when=dict(path=['battle_effects','effect','requested'],op='gt',value_path=['battle_effects','effect','completed']),enter=[],on_end=[],nodes={
                'first':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=path,value={'x':1})],commands=[dict(type='actor.position',args=dict(actor='1000'),args_from=dict(position=path))],to='last')]),
                'last':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=path,value={'x':2})] if overwrite else [],commands=[],end='complete')])})]
            compiler.link_timelines()
            flow=compiler.catalog[0]
            commands=[command for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
            binding=commands[0]['args_from']['position']
            self.assertEqual(binding!=path,overwrite)
            compiler.finalize(dict(catalog=compiler.catalog,world={}),compact_identifiers=False)
            self.assertNotIn('unused',compiler.world['effect'])
            self.assertEqual('bound' in compiler.world['effect'],overwrite)

    def test_unused_random_output_retains_the_seed_consumption(self):
        compiler=BattleEffectCompiler(None)
        compiler.world={'effect':dict(unused=0,literal=0)}
        operation=dict(op='random',path=['battle_effects','effect','unused'],maximum=7,seed_path=['random_seed'])
        compiler.catalog=[dict(id='effect',entry='end',nodes={'end':dict(transitions=[dict(automatic=True,effects=[operation,dict(op='set',path=['battle_effects','effect','literal'],value=4)],end='complete')])})]
        compiler.finalize(dict(catalog=compiler.catalog,world={}),compact_identifiers=False)
        self.assertEqual(compiler.catalog[0]['nodes']['end']['transitions'][0]['effects'],[operation])
        self.assertEqual(compiler.world,{'effect':{'unused':0}})

    def test_untextured_square_uses_its_authored_size_and_direct_color(self):
        data=struct.pack('<3H',0x4100,4,0)+bytes.fromhex('bf0a f1ff8000 be0000 8e')
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=data
        compiler.controller('square',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(compiler.actors[0]['effect_asset'],'battle-effect.solid')
        commands=[command for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertIn(dict(type='sprite.style',args=dict(actor='1000',scale=10)),commands)
        self.assertIn(dict(type='sprite.style',args=dict(actor='1000',color=[1,128/255,0,1])),commands)
        self.assertIn(dict(type='actor.visible',args=dict(actor='1000',visible=True)),commands)
        self.assertEqual(compiler.sprites['solid'].images[0][0].getpixel((0,0)),(255,255,255,255))

    def test_unknown_effect_instruction_cannot_be_silently_skipped(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('ff 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        with self.assertRaisesRegex(ValueError,'opcode ff'):
            compiler.controller('unknown',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})


class CameraClimbTests(unittest.TestCase):
    def test_linked_camera_target_vertical_velocity_moves_by_velocity_times_ticks(self):
        from asset_pipeline.battle_choreography import BattleChoreographyCompiler
        # Mode 11 header: (flags>>8)&7 = 3, plus 8 for bit 4000h; the program follows at relative 0.
        program=struct.pack('<2H',0x4300,0)+bytes.fromhex('a1a0 a71c a170 a712 8a a100 3f 988e')
        mode,commands=BattleChoreographyCompiler(None,animation=program).controller(0,linked_effects=True)
        self.assertEqual(mode,11)
        climbs=[command['args'] for command in commands if command['type']=='compiler.camera_velocity']
        self.assertEqual(climbs,[dict(component='target',velocity=-96,ticks=30),dict(component='target',velocity=112,ticks=20)])
        self.assertEqual(commands[-2],dict(type='wait',args=dict(ticks=16),**{'await':True}))
        with self.assertRaises(ValueError):BattleChoreographyCompiler(None,animation=program).controller(0)


class CameraActorGoalTests(unittest.TestCase):
    def test_linked_camera_goal_from_the_action_target_moves_without_a_frame_limit(self):
        from asset_pipeline.battle_choreography import BattleChoreographyCompiler
        # enemy.47.0 header 16c: A0 60, BC C0 (goal = target core), C3 1C, FB +8 r0, 30 E1 back, 8A.
        program=struct.pack('<2H',0x4300,0)+bytes.fromhex('a060 bcc0 c31c fb080000 30 e1ffff 8a a100 a77e 8e')
        mode,commands=BattleChoreographyCompiler(None,animation=program).controller(0,linked_effects=True)
        motion=next(command for command in commands if command['type']=='camera.motion')
        self.assertEqual(motion['args'],dict(component='target',destination_actor_role='target',speed=96*60/512,stop_distance=0,max_ticks=2**31-1))
        # A loop that does not return to its own wait is still rejected.
        with self.assertRaises(ValueError):BattleChoreographyCompiler(None,animation=struct.pack('<2H',0x4300,0)+bytes.fromhex('a060 bcc0 c31c fb080000 30 e1feff 8a 8e')).controller(0,linked_effects=True)

    def test_controller_resolves_the_goal_actor_from_its_action(self):
        compiler=BattleEffectCompiler(None)
        program=struct.pack('<2H',0x4300,0)+bytes.fromhex('a060 bcc0 c31c fb080000 30 e1ffff 8a a100 8e')
        compiler.sources[None]=program
        compiler.controller('camera',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target=4,origin=3)))
        motions=[command for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='camera.motion']
        self.assertEqual(motions[0]['args']['destination_actor'],'4')
        compiler=BattleEffectCompiler(None);compiler.sources[None]=program
        compiler.controller('camera',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target=4,origin=3),target_path=['battle','attack_target_actor']))
        motions=[command for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='camera.motion']
        self.assertEqual(motions[0]['args_from'],dict(destination_actor=['battle','attack_target_actor']))


class SpriteBallisticSpeedTests(unittest.TestCase):
    def test_op_88_launches_at_the_move_speed_toward_the_goal(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('a004 88 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        launch=next(command for node in compiler.catalog[0]['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['args'].get('ballistic'))
        self.assertEqual(launch['args'],dict(actor=launch['args']['actor'],ballistic=True,ground_destination=True,integration='explicit'))
        self.assertEqual(launch['args_from'],dict(ballistic_speed=['battle_effects','effect','motion_speed']))


class SharedPollingLoopTests(unittest.TestCase):
    def compile(self,code):
        compiler=BattleEffectCompiler(None)
        # cc 2000 places the data window so selector 0x81 reads a shared byte of the bundle.
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code).ljust(40,b'\x00')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        return compiler.catalog[0]['nodes']

    def test_body_between_the_test_and_its_back_jump_repeats_until_the_byte_is_set(self):
        # cc2000; FA 81 -> +9; body: 31 (two-frame wait); E1 back to FA; 8E.
        nodes=self.compile('cc2000 fa810800 31 e1fbff 8e')
        tests=[(key,node) for key,node in nodes.items() if any(edge.get('when',{}).get('op')=='ne' for edge in node['transitions'])]
        self.assertEqual(len(tests),1)
        key,test=tests[0]
        self.assertEqual(test['transitions'][0]['when'],dict(path=['battle_effects','_shared','bytes','0'],op='ne',value=0))
        back=[k for k,node in nodes.items() if node['transitions'][0].get('to')==key and k!=key and not k.endswith('.waiting')]
        self.assertTrue(back)

    def test_test_inside_the_loop_returns_to_the_loop_head(self):
        # head: 31; FA -> past the E1; body 31; E1 back to the head.
        nodes=self.compile('cc2000 31 fa810800 31 e1faff 8e')
        self.assertEqual(sum(any(edge.get('when',{}).get('op')=='ne' for edge in node['transitions']) for node in nodes.values()),1)

    def test_a_loop_that_never_yields_is_rejected(self):
        with self.assertRaisesRegex(ValueError,'never yields'):self.compile('cc2000 fa810900 a100 e1faff 8e')


class PreparedAbilityCastTests(unittest.TestCase):
    """Effect op c3 2f casts the ability resource the action prepared (800b9fb4 -> 800b7e94)."""
    def compiler(self,program,*,spawns=True):
        source=bytearray(68)
        struct.pack_into('<H',source,0,30)
        struct.pack_into('<H',source,60,64)
        struct.pack_into('<H',source,36,64)
        struct.pack_into('<2H',source,64,0,2)
        source.extend(bytes.fromhex(program))
        compiler=BattleEffectCompiler(None,{str(slot):{} for slot in (0,3)},clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        compiler.sources['enemy.1.0']=bytes(source)
        compiler.sprites['enemy.1.0']=SimpleNamespace(frame=lambda number:None,frame_count=2)
        # Ability 6: two programs, the second (word 6 | 1 << 9) plays one sound.
        compiler.sources['ability.6']=struct.pack('<3H',2,6,12)+struct.pack('<2H',0,2)+bytes.fromhex('8e00')+struct.pack('<2H',0,2)+bytes.fromhex('b9078e')
        compiler.sprites['ability.6']=SimpleNamespace(frame=lambda number:None,frame_count=1)
        if spawns:compiler.object_frame_sets.add('ability.6')
        return compiler

    @staticmethod
    def commands(flow):
        return [command for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]

    def test_cast_spawns_the_prepared_program_and_rebinds_the_sprite_sound_bank(self):
        compiler=self.compiler('b903 c32f b905 8e')
        root=compiler.on_foot_action('enemy.1.0',3,0,29,0,ability=6|1<<9)
        self.assertIn(root['flow']['id'],compiler.casting_roots)
        sounds=[command['args']['asset'] for command in self.commands(root['flow']) if command['type']=='sound.play']
        self.assertEqual(sounds,['battle.sprite.3','ability.6.5'])
        cast=next(flow for flow in compiler.catalog if '.cast.' in flow['id'])
        self.assertEqual([command['args']['asset'] for command in self.commands(cast) if command['type']=='sound.play'],['ability.6.7'])
        self.assertEqual(next(item for item in compiler.actors if item['id']==int(cast['enter_commands'][0]['args']['actor']))['effect_asset'],'battle-effect.ability.6')
        fades=[command['args'] for command in self.commands(root['flow']) if command['type']=='music.fade']
        self.assertEqual(fades,[dict(volume=0x60/127,ticks=0x78)])
        self.assertIn(dict(type='music.fade',args=dict(volume=1.0,ticks=0x50)),root['flow']['end_commands'])
        requests=[effect for node in root['flow']['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[]) if effect.get('op')=='add' and effect['path'][-1]=='requested']
        self.assertEqual(len(requests),1)

    def test_a_drawing_without_c3_2f_does_not_cast(self):
        compiler=self.compiler('b903 8e')
        root=compiler.on_foot_action('enemy.1.0',3,0,29,0,ability=6)
        self.assertNotIn(root['flow']['id'],compiler.casting_roots)
        self.assertFalse(any(command['type']=='music.fade' for command in self.commands(root['flow'])+root['flow']['end_commands']))

    def test_unprepared_or_frame_set_casts_are_rejected(self):
        with self.assertRaisesRegex(ValueError,'never prepared'):self.compiler('c32f 8e').on_foot_action('enemy.1.0',3,0,29,0)
        with self.assertRaisesRegex(ValueError,'own frame set'):self.compiler('c32f 8e',spawns=False).on_foot_action('enemy.1.0',3,0,29,0,ability=6)
        with self.assertRaisesRegex(ValueError,'Missing original prepared ability program'):self.compiler('c32f 8e').on_foot_action('enemy.1.0',3,0,29,0,ability=6|2<<9)
        # A child task's c3 2f still casts on the action sprite (800c3e1c), which a child drawing does not own.
        with self.assertRaisesRegex(ValueError,'not on a child task'):self.compiler('e00300 8e 00000200 c32f 8e').on_foot_action('enemy.1.0',3,0,29,0,ability=6)

    def test_each_prepared_ability_is_its_own_clip_only_when_the_drawing_casts(self):
        from asset_pipeline.battle_assets import BattleAssetImporter
        combat=dict(decisions=[dict(source=dict(slot=3,prepared_abilities=[[29,6],[29,6|1<<9]],ability_ids=[6]))])
        clips=BattleAssetImporter.enemy_attack_clips(self.compiler('c32f 8e'),combat,'enemy.1.0',3,0,29,0)
        self.assertEqual([clip.get('ability') for clip in clips],[6,6|1<<9])
        self.assertNotEqual(clips[0]['request'],clips[1]['request'])
        clips=BattleAssetImporter.enemy_attack_clips(self.compiler('8e'),combat,'enemy.1.0',3,0,29,0)
        self.assertEqual(len(clips),1);self.assertNotIn('ability',clips[0])
        compiler=self.compiler('8e')
        self.assertEqual([(clip['kind'],clip['animation'],clip['damage']) for clip in BattleAssetImporter.preparation_clips(compiler,combat,'enemy.1.0',3)],[('pose',0x11,-1)])
        self.assertEqual(BattleAssetImporter.preparation_clips(compiler,combat,'enemy.1.0',4),[])
