"""Synthetic nested-effect conversion contracts; no retail scripts or images."""
import struct
from copy import deepcopy
from types import SimpleNamespace
import unittest
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.battle_cinematic import BattleCinematicCompiler


class BattleEffectsTests(unittest.TestCase):
    def test_native_program_instances_share_code_without_copying_state(self):
        flows=[]
        for actor,identifier in enumerate(('first','second')):
            own=['battle_effects',identifier]
            flows.append(dict(id=identifier,entry='draw',when=dict(path=own+['requested'],op='gt',value_path=own+['completed']),nodes={'draw':dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=own+['value'],value=1)],commands=[dict(type='sprite.style',args=dict(actor=str(actor),scale=2))],end='complete')])}))
        program=dict(catalog=flows,world=dict(battle_effects={identifier:dict(value=index,requested=0,completed=0) for index,identifier in enumerate(('first','second'))}),source=dict(symbols={identifier:'battle.playback.'+identifier for identifier in ('first','second')}))
        original=deepcopy(program)
        BattleEffectCompiler.share_programs(program)
        self.assertEqual(program['world'],original['world'])
        self.assertEqual(len(program['configuration']['flow_templates']),1)
        self.assertEqual(flows[0]['template'],flows[1]['template'])
        for actor,flow in enumerate(flows):
            self.assertNotIn('nodes',flow)
            self.assertEqual(flow['context_path'],['battle_effects',flow['id']])
            self.assertEqual(flow['when'],original['catalog'][actor]['when'])
            self.assertEqual(flow['parameters'],{'0':str(actor),'1':2})
        body=program['configuration']['flow_templates'][flows[0]['template']]
        edge=body['nodes']['draw']['transitions'][0]
        self.assertEqual(edge['effects'][0]['path'],['_event_context','state','value'])
        self.assertEqual(edge['commands'][0]['args_from']['actor'],['_event_context','parameters','0'])
        self.assertEqual(program['source']['shared_programs']['stored_nodes'],1)
        with self.assertRaisesRegex(ValueError,'already lowered'):BattleEffectCompiler.share_programs(program)

    def test_effect_instances_share_body_with_distinct_child_and_entity_records(self):
        program=dict(catalog=[],world=dict(battle_effects={name:{} for name in ('first','second')}),source=dict(symbols={name:'battle.playback.'+name for name in ('first','second')}))
        for name,child,slot in (('first','child.a','0'),('second','child.b','3')):
            program['catalog'].append(dict(id=name,entry='request',nodes={'request':dict(transitions=[dict(automatic=True,
                effects=[dict(op='copy',path=['battle_effects',child,'requested'],value_path=['battle_slots',slot,'hp'])],
                commands=[dict(type='actor.position',args_from=dict(position=['battle_slots',slot,'home']))],end='complete')])}))
        BattleEffectCompiler.share_programs(program)
        self.assertEqual(len(program['configuration']['flow_templates']),1)
        first,second=program['catalog']
        self.assertEqual(first['template'],second['template'])
        self.assertEqual(first['bindings'],{'0':['battle_effects','child.a'],'1':['battle_slots','0']})
        self.assertEqual(second['bindings'],{'0':['battle_effects','child.b'],'1':['battle_slots','3']})
        self.assertEqual(program['world']['battle_effects'],{'first':{},'second':{}})

    def test_scoped_non_effect_programs_share_their_canonical_state_views(self):
        program=dict(catalog=[],world={},source={})
        for name in ('first','second'):
            own=['battle','popups',name]
            program['catalog'].append(dict(id=name,context_path=own,entry='fade',nodes={'fade':dict(transitions=[dict(automatic=True,
                effects=[dict(op='math',path=own+['opacity'],operator='sub',value=1,bits=8,signed=False)],
                commands=[dict(type='screen.quads.style',args=dict(key=name),args_from=dict(opacity=own+['opacity']))],end='complete')])}))
        BattleEffectCompiler.share_programs(program)
        self.assertEqual(len(program['configuration']['flow_templates']),1)
        for name,flow in zip(('first','second'),program['catalog']):
            self.assertEqual(flow['context_path'],['battle','popups',name])
        body=next(iter(program['configuration']['flow_templates'].values()))
        self.assertEqual(body['nodes']['fade']['transitions'][0]['effects'][0]['path'],['_event_context','state','opacity'])

    def test_native_program_binding_preserves_facts_literals_and_existing_argument_sources(self):
        program=dict(catalog=[],world=dict(battle_effects={'first':{},'second':{}}),source=dict(symbols={identifier:'battle.playback.'+identifier for identifier in ('first','second')}))
        for identifier in ('first','second'):
            own=['battle_effects',identifier]
            program['catalog'].append(dict(id=identifier,entry='draw',nodes={'draw':dict(transitions=[dict(automatic=True,
                when=dict(scope='facts',path=['battle_effects','first','flag'],value_path=own+['flag']),
                effects=[dict(op='copy',path=own+['value'],scope='facts',value_path=['battle_effects','first','value']),dict(op='set',path=own+['literal'],value={'$ref':['battle_effects','first']})],
                commands=[dict(type='sprite.style',args=dict(actor=identifier),args_from=dict(actor=['selected_actor']))],end='complete')])}))
        BattleEffectCompiler.share_programs(program)
        self.assertEqual(len(program['configuration']['flow_templates']),1)
        edge=next(iter(program['configuration']['flow_templates'].values()))['nodes']['draw']['transitions'][0]
        self.assertEqual(edge['when']['path'],['battle_effects','first','flag'])
        self.assertEqual(edge['when']['value_path'],['_event_context','state','flag'])
        self.assertEqual(edge['effects'][0]['value_path'],['battle_effects','first','value'])
        self.assertEqual(edge['effects'][1]['value'],{'$ref':['battle_effects','first']})
        self.assertEqual(edge['commands'][0]['args_from'],dict(actor=['selected_actor']))
        self.assertEqual(edge['commands'][0]['args'],{})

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

    def test_serial_attack_binds_live_target_without_recompiling_sprite_program(self):
        source=bytearray(68)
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
        self.assertEqual([command['args']['visible'] for command in hit['flow']['end_commands'] if command['type']=='actor.visible' and command['args']['actor']=='3'],[True])
        compiler.sources['party.base.0']=bytes(data)
        with self.assertRaisesRegex(ValueError,'Unverified on-foot'):
            compiler.on_foot_action('party.base.0',0,3,21,0,reaction=True)

    def test_gear_effect_entry_retains_its_attachment_contract(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<2H',1,4)+struct.pack('<3H',0x500,4,0)+bytes.fromhex('8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        record=dict(animation=0,auxiliary_bundle=False,scale=256,bone=0,offset=[0,0,0],flags=0,placement=0,absolute_yaw=False)
        request=compiler.compile('gear.effect',dict(record=record,actor='0'),SimpleNamespace(scale=1))
        self.assertEqual(request,['battle_effects','gear.effect','requested'])
        self.assertEqual(compiler.catalog[0]['enter_commands'][0]['args']['node'],'Gear')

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

    def test_approach_callback_interrupts_a_native_hold_loop(self):
        compiler=BattleEffectCompiler(None,clock_path=['presentation','actor_tick'])
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('bcc0 fb080008 31 e1ffff 8b8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),dict(context=dict(target='0'),damage_display_path=['battle','display','requested']))
        compiler.roots=['effect'];compiler.link_timelines()
        self.assertEqual({flow['id'] for flow in compiler.catalog},{'effect','effect.approach'})
        root=next(flow for flow in compiler.catalog if flow['id']=='effect')
        callback=compiler.interruptions['effect']['entry']
        self.assertTrue(root['cancel_wait_on_end'])
        for key in compiler.interruptions['effect']['watched']:
            edge=root['nodes'][key]['transitions'][0]
            self.assertTrue(edge['cancel_wait'])
            self.assertEqual(edge['to'],callback)
        monitor=next(flow for flow in compiler.catalog if flow['id']=='effect.approach')
        self.assertEqual(monitor['nodes']['wait']['transitions'][0]['commands'][0]['args']['radius'],.25)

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
        interruption=compiler.interruptions['travel']
        self.assertEqual(flow['nodes'][interruption['entry']]['transitions'][0]['end'],'complete')
        self.assertTrue(any(edge.get('to')=='1' for node in flow['nodes'].values() for edge in node['transitions']))
        self.assertTrue(all(flow['nodes'][key]['transitions'][0].get('cancel_wait') for key in interruption['watched']))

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
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        names=[command['args']['name'] for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.animation']
        self.assertEqual(names,['frame.1.flip1','frame.2.flip1','frame.1.flip1','frame.3'])
        self.assertEqual(compiler.frame_styles[None],{'frame.1.flip1':dict(frame=1,ticks=1,flip_x=True,flip_y=False),'frame.2.flip1':dict(frame=2,ticks=1,flip_x=True,flip_y=False)})

    def test_scale_deltas_double_and_wrap_like_source_shorts(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('e7ffff e70100 e9ff7f ea0080 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        commands=[command['args'] for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='sprite.style']
        self.assertEqual([command['scale'] for command in commands if 'scale' in command],[8190/4096,2])
        self.assertEqual([command['scale_x_delta'] for command in commands if 'scale_x_delta' in command],[-2/4096])
        self.assertEqual([command['scale_y_delta'] for command in commands if 'scale_y_delta' in command],[0])

    def test_rectangle_tasks_ignore_transform_block_operations(self):
        compiler=BattleEffectCompiler(None)
        compiler.sources[None]=struct.pack('<3H',0x4100,4,0)+bytes.fromhex('cf0010 e9ffff eaffff b500 e70080 8e')
        compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        commands=[command for flow in compiler.catalog for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
        self.assertFalse(any(command['type']=='sprite.style' for command in commands))

    def test_gpu_refresh_keeps_the_current_native_frame_without_admitting_subgroups(self):
        compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('be0700 93 20 8e')
        frames=[];compiler.sprites[None]=SimpleNamespace(frame=lambda number:frames.append(number))
        compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})
        self.assertEqual(frames,[7,6])
        compiler=BattleEffectCompiler(None);compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex('cf0002 93 8e');compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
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

    def test_invalid_sprite_calls_fail_conversion(self):
        for code,message in (('85','return stack underflow'),('e20000','call stack overflow'),('e10000','Unbounded battle effect program')):
            compiler=BattleEffectCompiler(None)
            compiler.sources[None]=struct.pack('<3H',0x500,4,0)+bytes.fromhex(code)
            compiler.sprites[None]=SimpleNamespace(frame=lambda number:None)
            with self.assertRaisesRegex(ValueError,message):
                compiler.controller('effect',None,0,None,dict(color=[128]*3,scale=2,velocity=[0,0,0]),{})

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
