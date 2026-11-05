"""Xenogears combat rules compiled offline into native WoL event graphs.

HP/EP/fuel application follows retail US 80085618 and 800883ac,
with Noah battle.cpp as a structural reference. Damage calculation and audiovisual playback are separate stages.
The game receives predicates and integer mutations, not a source-code VM.
"""
import math


class BattleRulesCompiler:
    CAMERA_FIT_COMMAND=dict(type='camera.fit',args=dict(reference_distance=64,minimum_distance=16,radius=120,reference_size=[320,224],elevation=3*math.pi/32,response=.125,quantum=1/64,projection_quantum=1,visible_only=False),args_from=dict(actors=['battle','controls','camera_actors']))
    @classmethod
    def from_disc(cls,disc,field,battle,*,party=(),character_library=(),party_capacity=3):
        """Link converted encounter decisions and implemented damage rules.

        The package imports character definitions and formation records. Entry
        binds live membership to the canonical entity records. Native flows own turn progression,
        calculation, AP input and the action queue. Campaign installation
        remains gated until the menu, death/reward and encounter boundaries
        are connected to the installed playback library.
        """
        from copy import deepcopy
        import hashlib
        import struct
        from .battle_assets import BattleAssetImporter
        from .rig_assets import RigAssetImporter
        from .xenogears_disc import unpack
        if character_library:
            if not isinstance(party_capacity,int) or not 1<=party_capacity<=3:raise ValueError('Invalid Xenogears party slot capacity.')
            party=tuple(character_library[:party_capacity])
        party_slots=tuple(range(party_capacity if character_library else len(party)))
        importer=BattleAssetImporter(disc,field,battle)
        program=importer.enemy_decisions()
        if party:
            program['initial_world'].update(importer.battle_state(party))
            program['initial_world']['gold']=disc.initial_campaign_state()['gold']
            program['initial_world'].update({key:disc.initial_campaign_state()[key] for key in ('inventory','inventory_slots')})
            program['actions']={}

        damage=cls.damage_application()
        program['initial_world'].update(damage['initial_world'])
        program['initial_world']['battle'].update(attack_request=0,attack_completed=0,calculation_completed=0,attack_actor=-1,attack_target=-1,attack_id=-1,player_request=0,player_started=0,player_finished=0,formation_committed=False,selected_target=-1)
        banks=RigAssetImporter.parts(disc.file(disc.dirs[12]+1))
        data=unpack(banks[3])
        if len(data)<11*40:raise ValueError('Truncated common enemy attack records.')
        drains=[];physicals=[];pending=set()
        for flow in list(program['catalog']):
            actor=flow['source']['slot']
            for attack_id in flow['source']['attack_ids']:
                if attack_id>=11:raise ValueError('Unverified common enemy attack index.')
                record=data[attack_id*40:(attack_id+1)*40]
                kind=record[0x16]
                if kind not in (0,3):pending.add(kind);continue
                compiler=cls.physical if kind==0 else cls.drain
                for target in range(3):
                    flow=compiler(record,actor,target,attack_id)
                    flow['when']['all'][0]['value_path']=['battle','calculation_completed']
                    flow['on_end']=[dict(op='copy',path=['battle','calculation_completed'],value_path=['battle','attack_request'])]
                    program['catalog'] += [flow,cls.post_attack(record,actor,target,attack_id)]
                (physicals if kind==0 else drains).append(dict(actor=actor,attack=attack_id))
        if len(party)>3 or any(character not in (0,2) for character in party):
            raise ValueError('Only Fei and Citan basic player attacks are verified for this battle linker.')
        player_hashes={}
        targets=sorted({flow['source']['slot'] for flow in program['catalog'] if flow['id'].startswith('battle.enemy.')})
        if character_library and tuple(character_library)!=(0,2):
            raise ValueError('Only the verified Fei/Citan character library is currently available.')
        for actor in party_slots:
            character=party[actor] if actor<len(party) else character_library[0]
            profiles={}
            for member in character_library or tuple(dict.fromkeys(party)):
                player_data=unpack(banks[4+member])
                if len(player_data)<7*40:raise ValueError('Truncated basic player attack records.')
                profiles[member]=player_data;player_hashes[str(member)]=hashlib.sha256(player_data).hexdigest()
            # One encounter contains character programs, not installed party
            # combinations. The live bound entity selects its own native rules.
            for attack_id in range(7):
                for target in targets:
                    for compiler in (cls.physical,cls.post_attack):
                        variants={member:compiler(data[attack_id*40:(attack_id+1)*40],actor,target,attack_id) for member,data in profiles.items()}
                        flow=deepcopy(next(iter(variants.values())))
                        if len(variants)>1:
                            flow['entry']='character';flow['nodes']={'character':dict(transitions=[dict(automatic=True,when=dict(path=['battle_slots',str(actor),'character'],value=member),to=f'character.{member}.'+variant['entry']) for member,variant in variants.items()])}
                            for member,variant in variants.items():
                                for key,node in variant['nodes'].items():
                                    copied=deepcopy(node)
                                    for edge in copied['transitions']:
                                        if 'to' in edge:edge['to']=f'character.{member}.'+edge['to']
                                    flow['nodes'][f'character.{member}.'+key]=copied
                            flow['source']['character_library']=list(profiles)
                        if compiler==cls.physical:
                            flow['when']['all'][0]['value_path']=['battle','calculation_completed']
                            flow['on_end']=[dict(op='copy',path=['battle','calculation_completed'],value_path=['battle','attack_request'])]
                        program['catalog'].append(flow)
                physicals += [dict(actor=actor,attack=attack_id,character=member) for member in profiles]
        if drains or physicals:
            overlay=unpack(disc.file(disc.dirs[1]+14))
            digest=hashlib.sha256(overlay).hexdigest()
            if digest!='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291':raise ValueError('Unverified retail battle-rule implementation.')
            program['source']['handler_sha256']=digest
            if party:
                # Retail 800c34b4 maps the previous basic chain and AP cost to
                # the next one-based attack. Keep the table from this disc.
                chain=struct.unpack_from('<24B',overlay,0x800c34b4-0x8006faf0)
                program['initial_world']['battle'].update(phase='loading',remaining_ap=0,chain=0,attack_chain_table={str(cost):list(chain[cost-1::3]) for cost in (1,2,3)})
                for slot in party_slots:
                    own=['battle'];actor=['battle_slots',str(slot)]
                    # Retail characterPerformDefendAction (8009aa44) sets
                    # entity flag1. Its lifetime ends at this actor's next
                    # source turn, not at an enemy turn or a render update.
                    program['actions'][f'battle.defend.{slot}']=dict(when={'all':[
                        dict(path=own+['phase'],value='player'),dict(path=own+['active_slot'],value=slot),
                        dict(path=own+['formation_committed'],value=False),
                        dict(path=own+['action_queue','sequence_completed'],value_path=own+['action_queue','sequence_requested']),
                        dict(path=own+['cycle','turn_requested'],op='gt',value_path=own+['cycle','turn_completed']),
                        dict(path=actor+['filled'],value=True),dict(path=actor+['mounted'],value=False),dict(path=actor+['hp'],op='gt',value=0),
                        {'not':dict(path=actor+['status7c'],op='mask',value=0x8000)},
                    ]},effects=[dict(op='math',path=actor+['entity_flags'],operator='bit_or',value=1,bits=8,signed=False),dict(op='copy',path=own+['cycle','turn_completed'],value_path=own+['cycle','turn_requested'])])
                    # Once an attack has committed, cancel ends this turn via
                    # the same return-home playback barrier as an exhausted AP
                    # chain. It never fabricates a playback acknowledgement.
                    program['actions'][f'battle.end_attack.{slot}']=dict(when={'all':[
                        dict(path=own+['phase'],value='player'),dict(path=own+['active_slot'],value=slot),
                        dict(path=own+['formation_committed'],value=True),dict(path=own+['remaining_ap'],op='gt',value=0),
                        dict(path=own+['action_queue','sequence_completed'],value_path=own+['action_queue','sequence_requested']),
                        dict(path=own+['cycle','turn_requested'],op='gt',value_path=own+['cycle','turn_completed']),
                        dict(path=actor+['filled'],value=True),dict(path=actor+['mounted'],value=False),dict(path=actor+['hp'],op='gt',value=0),
                    ]},effects=[dict(op='set',path=own+['phase'],value='returning'),
                        dict(op='set',path=own+['player_plan'],value=dict(actions={},length=0)),
                        dict(op='set',path=own+['action_queue','expected_actor'],value=str(slot)),
                        dict(op='set',path=own+['action_queue','expected_program'],value='player.cancel'),
                        dict(op='add',path=own+['action_queue','sequence_requested'],value=1)])
                    program['catalog'].append(dict(id=f'battle.player_cancel.{slot}',auto_start=True,repeatable=True,journal_transitions=False,
                        when={'all':[dict(path=own+['phase'],value='returning'),dict(path=own+['active_slot'],value=slot),dict(path=own+['cycle','turn_requested'],op='gt',value_path=own+['cycle','turn_completed'])]},entry='returned',
                        nodes={'returned':dict(transitions=[dict(automatic=True,when=dict(path=own+['action_queue','sequence_completed'],value_path=own+['action_queue','sequence_requested']),
                            effects=[dict(op='copy',path=own+['cycle','turn_completed'],value_path=own+['cycle','turn_requested'])],end='complete')])}))
                    valid_targets={'any':[{'all':[
                        dict(scope='facts',path=['target'],value=target),
                        dict(path=['battle_slots',str(target),'filled'],value=True),
                        dict(path=['battle_slots',str(target),'hidden'],value=False),
                        dict(path=['battle_slots',str(target),'hp'],op='gt',value=0),
                        {'not':dict(path=['battle_slots',str(target),'status7c'],op='mask',value=0xc001)},
                        {'any':[{'all':[dict(path=actor+['row'],value=origin),dict(path=['battle_slots',str(target),'row'],value=destination),dict(path=['battle_layout','accessible',str(origin),str(destination)],value=True)]} for origin in range(4) for destination in range(4)]},
                    ]} for target in targets]}
                    program['actions'][f'battle.target.{slot}']=dict(when={'all':[dict(path=own+['phase'],value='player'),dict(path=own+['active_slot'],value=slot),dict(path=own+['remaining_ap'],op='gt',value=0),dict(path=own+['formation_committed'],value=False),{'not':dict(path=actor+['commands_enabled'],op='mask',value=0x40)},dict(path=own+['action_queue','sequence_completed'],value_path=own+['action_queue','sequence_requested']),dict(path=actor+['hp'],op='gt',value=0),dict(path=actor+['filled'],value=True),dict(path=actor+['mounted'],value=False),{'not':dict(path=actor+['status7c'],op='mask',value=0xc002)},valid_targets]},effects=[dict(op='copy',path=own+['selected_target'],scope='facts',value_path=['target'],rounding='floor',bits=8,signed=False),dict(op='set',path=own+['player_plan'],value=dict(actions={'0':dict(kind='approach',target_mask=1,delay=0)},length=1)),dict(op='math',path=own+['player_plan','actions','0','target_mask'],operator='shift_left',value_path=own+['selected_target'],bits=16,signed=False),dict(op='set',path=own+['action_queue','expected_actor'],value=str(slot)),dict(op='set',path=own+['action_queue','expected_program'],value='player.approach'),dict(op='add',path=own+['action_queue','sequence_requested'],value=1)])
                    for cost in (1,2,3):
                        program['actions'][f'battle.attack.{slot}.{cost}']=dict(when={'all':[
                            dict(path=own+['phase'],value='player'),dict(path=own+['active_slot'],value=slot),
                            dict(path=own+['remaining_ap'],op='gte',value=cost),dict(path=own+['chain'],op='in',value=list(range(8))),dict(path=own+['action_queue','sequence_completed'],value_path=own+['action_queue','sequence_requested']),
                            dict(path=actor+['hp'],op='gt',value=0),dict(path=actor+['filled'],value=True),dict(path=actor+['mounted'],value=False),
                            {'not':dict(path=actor+['status7c'],op='mask',value=0xc002)},{'not':dict(path=actor+['commands_enabled'],op='mask',value=0x8000>>(cost-1))},{'any':[dict(path=own+['formation_committed'],value=False),dict(scope='facts',path=['target'],value_path=own+['attack_target'])]},valid_targets,
                        ]},effects=[
                            dict(op='copy',path=own+['chain'],value_path=own+['attack_chain_table',str(cost)],index_path=own+['chain']),
                            dict(op='copy',path=own+['attack_id'],value_path=own+['chain'],offset=-1,rounding='floor',bits=8,signed=False),
                            dict(op='math',path=own+['remaining_ap'],operator='sub',bits=8,signed=False,value=cost),
                            dict(op='set',path=own+['attack_actor'],value=slot),
                            dict(op='copy',path=own+['attack_target'],scope='facts',value_path=['target'],rounding='floor',bits=8,signed=False),
                            dict(op='set',path=own+['player_hit_mask'],value=1),dict(op='math',path=own+['player_hit_mask'],operator='shift_left',value_path=own+['attack_target'],bits=16,signed=False),
                            dict(op='add',path=own+['player_request'],value=1),dict(op='set',path=own+['phase'],value='resolving'),
                        ])
                    # AP selection, row commitment, calculation and drawing
                    # share the same serial queue used by enemy plans. The
                    # first committed basic relocates the player's formation;
                    # selecting an approach alone does not relocate it.
                    queue=own+['action_queue'];plan=own+['player_plan']
                    packet=dict(actions={'0':dict(kind='relocate',target_mask=0,delay=0),'1':dict(kind='attack',target_mask=0,damage_record=0,animation=0)},length=2)
                    prepare=[dict(op='set',path=plan,value=packet),dict(op='copy',path=plan+['actions','0','target_mask'],value_path=own+['player_hit_mask'])]
                    prepare += [dict(op='copy',path=plan+['actions','1',field],value_path=own+[source]) for field,source in (('target_mask','player_hit_mask'),('damage_record','attack_id'),('animation','attack_id'))]
                    continuing={'all':[dict(path=own+['remaining_ap'],op='gt',value=0),dict(path=actor+['hp'],op='gt',value=0),{'any':[{'all':[dict(path=own+['attack_target'],value=target),dict(path=['battle_slots',str(target),'hp'],op='gt',value=0)]} for target in targets]}]}
                    nodes={
                        'first':dict(transitions=[dict(automatic=True,when=dict(path=own+['formation_committed'],value=False),effects=[dict(op='set',path=own+['formation_committed'],value=True)],to='publish'),dict(automatic=True,effects=[dict(op='copy',path=plan+['actions','0'],value_path=plan+['actions','1']),dict(op='set',path=plan+['length'],value=1)],to='publish')]),
                        'publish':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=queue+['expected_actor'],value=str(slot)),dict(op='set',path=queue+['expected_program'],value='player.attack'),dict(op='add',path=queue+['sequence_requested'],value=1)],to='played')]),
                        'played':dict(transitions=[dict(automatic=True,when=dict(path=queue+['sequence_completed'],value_path=queue+['sequence_requested']),to='finish')]),
                        'finish':dict(transitions=[dict(automatic=True,when=continuing,effects=[dict(op='set',path=own+['phase'],value='player')],end='complete'),dict(automatic=True,effects=[dict(op='copy',path=own+['cycle','turn_completed'],value_path=own+['cycle','turn_requested'])],end='complete')]),
                    }
                    program['catalog'].append(dict(id=f'battle.player_commit.{slot}',auto_start=True,repeatable=True,journal_transitions=False,entry='first',when={'all':[dict(path=own+['phase'],value='resolving'),dict(path=own+['attack_actor'],value=slot),dict(path=own+['player_request'],op='gt',value_path=own+['player_started'])]},enter=[dict(op='copy',path=own+['player_started'],value_path=own+['player_request'])]+prepare,on_end=[dict(op='copy',path=own+['player_finished'],value_path=own+['player_started'])],nodes=nodes))
        for timing in (cls.readiness(),cls.readiness_reload(),cls.readiness_initialize(),cls.turn_selection()):
            program['catalog']+=timing['catalog'];program['initial_world']['battle'].update(timing['initial_world']['battle'])
        program['catalog']+=damage['catalog']
        displays=cls.damage_displays();program['catalog']+=displays['catalog'];program['initial_world']['battle'].update(displays['initial_world']['battle']);program['initial_world'].setdefault('presentation',dict(actor_tick=0))
        if party:
            inventory=cls.item_inventory()
            program['catalog']+=inventory['catalog'];program['initial_world']['battle'].update(inventory['initial_world']['battle'])
            selection=cls.item_selection(unpack(banks[2]),party_slots)
            program['catalog']+=selection['catalog'];program['actions'].update(selection['actions'])
            program['initial_world']['battle']['items'].update(selection['initial_world']['battle'].pop('items'))
            program['initial_world']['battle'].update(selection['initial_world']['battle'])
            end_turn_slots=[flow['source']['slot'] for flow in program['catalog'] if flow['id'].startswith('battle.enemy.') and flow['source']['program']==3]
            cycle=cls.turn_cycle(party_slots,targets,end_turn_slots=end_turn_slots)
            program['catalog']+=cycle['catalog'];program['initial_world']['battle'].update(cycle['initial_world']['battle']);program['actions'].update(cycle['actions'])
            sequence=cls.action_sequence(targets,player_slots=party_slots)
            program['catalog']+=sequence['catalog'];program['initial_world']['battle'].update(sequence['initial_world']['battle'])
            calculation=cls.action_plan_calculation(program['catalog'],targets,party_slots)
            # Queue preparation already embeds the physical/drain/post bodies
            # and completes their request counters before returning. Keeping
            # the standalone definitions duplicates every actor/target/record
            # graph even though the queue owns all attack requests here.
            # Item use still invokes the independent damage-application flow.
            program['catalog']=[flow for flow in program['catalog'] if not flow['id'].startswith(('battle.rules.physical.','battle.rules.drain.','battle.rules.post.'))]
            for flow in program['catalog']:
                if flow['id']=='battle.rules.apply_damage':flow['when']={'all':[flow['when'],dict(path=['battle','inline_calculation'],value=False)]}
            program['catalog']+=calculation['catalog'];program['initial_world']['battle'].update(calculation['initial_world']['battle']);program['configuration']['transition_budget']=32768


            program['actions']['battle.tick']=dict(effects=[dict(op='copy',path=['presentation','actor_tick'],scope='facts',value_path=['actor_tick'])])
            frame_updates=[];frame_guards=[]
            for slot in tuple(party_slots)+tuple(targets):
                actor=['battle_slots',str(slot)];raw=['frame_extents',str(slot)]
                frame_guards += [dict(scope='facts',path=raw,op='gte',value=0),dict(scope='facts',path=raw,op='lte',value=255)]
                frame_updates += [dict(op='copy',path=actor+['frame_header_extent'],scope='facts',value_path=raw,rounding='floor',bits=8,signed=False),dict(op='copy',path=actor+['frame_extent_scale'],value_path=actor+['source_scale']),dict(op='copy',path=actor+['frame_extent'],value_path=actor+['frame_header_extent']),dict(op='math',path=actor+['frame_extent'],operator='mul',value_path=actor+['frame_extent_scale'],bits=32,signed=True),dict(op='math',path=actor+['frame_extent'],operator='div',value=4096,bits=16,signed=False)]
                height=['frame_heights',str(slot)]
                frame_guards += [dict(scope='facts',path=height,op='gte',value=0),dict(scope='facts',path=height,op='lte',value=255)]
                frame_updates += [dict(op='copy',path=actor+['frame_header_height'],scope='facts',value_path=height,rounding='floor',bits=8,signed=False),dict(op='copy',path=actor+['frame_height'],value_path=actor+['frame_header_height']),dict(op='math',path=actor+['frame_height'],operator='mul',value_path=actor+['frame_extent_scale'],bits=32,signed=True),dict(op='math',path=actor+['frame_height'],operator='div',value=4096,bits=16,signed=False)]
            frame_updates.append(dict(op='set',path=['battle','target_markers','ready'],value=True))
            program['actions']['battle.frames']=dict(when={'all':frame_guards},effects=frame_updates)
            tick_updates=[];scale_guards=[]
            for operation in frame_updates:
                if operation['op']=='copy' and operation['path'][-1]=='frame_extent_scale':
                    slot=operation['path'][1];tick_updates.append(dict(operation,scope='facts',value_path=['frame_scales',slot]))
                    scale_guards += [dict(scope='facts',path=['frame_scales',slot],op='gte',value=0),dict(scope='facts',path=['frame_scales',slot],op='lte',value=32767)]
                else:tick_updates.append(operation)
            program['actions']['battle.tick']['effects']+=tick_updates
            program['actions']['battle.tick']['when']={'all':frame_guards+scale_guards}
            targeting=cls.target_priority(program['actions'],party_slots,targets)
            program['catalog']+=targeting['catalog'];program['initial_world']['battle'].update(targeting['initial_world']['battle']);program['actions'].update(targeting['actions'])
            navigation=cls.target_navigation();program['catalog']+=navigation['catalog'];program['initial_world']['battle'].update(navigation['initial_world']['battle'])
            templates=[list(overlay[pointer-0x8006faf0:pointer-0x8006faf0+8]) for pointer in struct.unpack_from('<19I',overlay,0x800c20f0-0x8006faf0)]
            loadouts={str(index):templates[index]+templates[16][:4]+templates[17][:4]+[255]*12 for index in range(16)}
            escape=cls.escape(program['actions'],party_slots)
            program['catalog']+=escape['catalog'];program['initial_world']['battle'].update(escape['initial_world']['battle']);program['actions'].update(escape['actions'])
            controls=cls.player_attack_input(program['actions'],party_slots,targets,loadouts)
            program['catalog']+=controls['catalog'];program['initial_world']['battle'].update(controls['initial_world']['battle']);program['initial_world']['input']=controls['initial_world']['input'];program['actions'].update(controls['actions'])
            boot=disc.executable();boot_load=struct.unpack_from('<I',boot,24)[0]
            marker_colors=[min(255,((struct.unpack_from('<h',boot,2048+0x800523f0-boot_load+phase*64*4)[0]+4096)>>6)+128) for phase in range(64)]
            markers=cls.target_markers(marker_colors,tuple(party_slots)+tuple(targets))
            program['catalog']+=markers['catalog'];program['initial_world']['battle'].update(markers['initial_world']['battle']);program['actions'].update(markers['actions'])

            # HP changes during queue preparation. Death presentation must not
            # start until the hits and their effects have retired, before the
            # queued return home. Collect the whole batch before waiting,
            # so simultaneous deaths
            # retain their independent source sprite programs.
            death_slots=tuple(party_slots)+tuple(targets)
            death=['battle','deaths'];death_nodes={};new_deaths=[]
            program['initial_world']['battle']['deaths']=dict(requested=0,completed=0,slots={str(slot):dict(requested=0,completed=0,running=0,scheduled=False) for slot in death_slots})
            program['initial_world']['presentation'].setdefault('effects_active',0)
            for index,slot in enumerate(death_slots):
                actor=['battle_slots',str(slot)];own=death+['slots',str(slot)]
                eligible={'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['mounted'],value=False),dict(path=actor+['hp'],value=0),dict(path=actor+['status7c'],op='mask',value=0x8000),dict(path=own+['scheduled'],value=False)]}
                new_deaths.append(eligible)
                following=f'collect.{index+1}' if index+1<len(death_slots) else 'wait'
                death_nodes[f'collect.{index}']=dict(transitions=[dict(automatic=True,when=eligible,effects=[dict(op='set',path=own+['scheduled'],value=True),dict(op='add',path=own+['requested'],value=1)],to=following),dict(automatic=True,to=following)])
            death_nodes['wait']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=death+['slots',str(slot),'completed'],value_path=death+['slots',str(slot),'requested']) for slot in death_slots]},effects=[dict(op='copy',path=death+['completed'],value_path=death+['requested'])],end='complete')])
            program['catalog'].append(dict(id='battle.deaths',auto_start=True,repeatable=True,journal_transitions=False,entry='collect.0',when={'all':[{'any':new_deaths},{'any':[dict(path=['battle','action_queue','sequence_completed'],value_path=['battle','action_queue','sequence_requested']),dict(path=['battle','action_queue','action','kind'],value='return')]},dict(path=['presentation','effects_active'],value=0)]},enter=[dict(op='add',path=death+['requested'],value=1)],nodes=death_nodes))


        if party_slots:
            actor_state=program['initial_world']['battle_slots']
            counts={}
            for slot in party_slots:
                row=importer.configuration[4+slot]&127
                if row>=4:raise ValueError('Invalid authored party slot layout.')
                member=counts.get(row,0);counts[row]=member+1
                actor_state[str(slot)].update(row=row,member=member,home=deepcopy(program['initial_world']['battle_layout']['positions'][str(row)][member]))
            states=[]
            for slot in party_slots:
                state={key:deepcopy(value) for key,value in actor_state[str(slot)].items() if key not in disc.CHARACTER_STATS and key not in ('ap_per_turn','character','abilities_0','abilities_1','abilities_2','abilities_3')}
                state.update(filled=True,commands_default=0);states.append(state)
            entry=[dict(op='bind_roster',path=['battle_slots'],roster_path=['party'],records_path=['actors'],capacity=len(party_slots),empty=deepcopy(actor_state['11']),member_field='character',slot_state=states),dict(op='add',path=['battle','items','inventory','requested'],value=1)]
            for slot in party_slots:
                # The initializer runs only for the live roster prefix.
                key=f'actor.{slot}';following=f'actor.{slot+1}' if slot+1<len(party_slots) else 'ready'
                nodes=program.setdefault('_party_entry_nodes',{});nodes[key]=dict(transitions=[])
                for row in range(4):
                    formation=['battle_formations',str(row)]
                    guard={'all':[dict(path=['battle_slots',str(slot),'filled'],value=True),dict(path=['battle_slots',str(slot),'row'],value=row)]}
                    nodes[key]['transitions'].append(dict(automatic=True,when=guard,effects=[dict(op='copy',path=['battle_slots',str(slot),'commands_default'],value_path=['battle_slots',str(slot),'commands_enabled']),dict(op='add',path=formation+['count'],value=1),dict(op='math',path=formation+['member_mask'],operator='bit_or',value=1<<states[slot]['member'],bits=8,signed=False)],to=following))
                nodes[key]['transitions'].append(dict(automatic=True,to=following))
            for slot in targets:
                identifier=f'enemy.{field}.{battle}.{slot}'
                entry += [dict(op='set',path=['actors',identifier],value=deepcopy(actor_state[str(slot)])),dict(op='bind',path=['battle_slots',str(slot)],value_path=['actors',identifier])]
            entry += [dict(op='set',path=['battle_formations',str(row)],value=dict(count=0,member_mask=0)) for row in range(4)]
            conditions=tuple(name for name in disc.CHARACTER_STATS if name.startswith('status'))+('commands_enabled',)
            program['initial_world']['battle']['entry_conditions']={str(slot):{} for slot in party_slots}
            entry += [dict(op='copy',path=['battle','entry_conditions',str(slot),name],value_path=['battle_slots',str(slot),name]) for slot in party_slots for name in conditions]
            supported=list(character_library or tuple(dict.fromkeys(party)))
            membership=[dict(path=['party','0'],op='exists',value=True)]
            membership += [{'any':[dict(path=['party',str(slot)],op='exists',value=False),dict(path=['party',str(slot)],op='in',value=supported)]} for slot in party_slots]
            program['actions']['battle.enter']=dict(when={'all':membership},effects=entry+[dict(op='set',path=['battle','party_entered'],value=True)])
            records=deepcopy(program['initial_world']['character_stats'])
            program['initial_world'].update(party=[] if character_library else list(party),actors=records)
            program['initial_world']['character_stats']={key:{'$ref':['actors',key]} for key in records}
            program['configuration']['reference_roots']=[['actors','character_stats','battle_slots']]
            program['initial_world']['battle']['party_entered']=False
            nodes=program.pop('_party_entry_nodes')
            # The retail loader assigns getEntityToFace to each party slot
            # before the turn loop. Keep that canonical remembered target;
            # Item cancellation and later attack selection both read it.
            for slot in party_slots:
                name='ready' if slot==party_slots[0] else f'target.initialize.{slot}'
                following=f'target.initialize.{slot+1}' if slot!=party_slots[-1] else 'cycle.ready'
                nodes[name]=dict(transitions=[dict(automatic=True,when=dict(path=['battle_slots',str(slot),'filled'],value=True),effects=[dict(op='set',path=['battle','target_priority','actor'],value=slot),dict(op='add',path=['battle','target_priority','requested'],value=1)],to=name+'.wait'),dict(automatic=True,to=following)])
                nodes[name+'.wait']=dict(transitions=[dict(automatic=True,when=dict(path=['battle','target_priority','completed'],value_path=['battle','target_priority','requested']),effects=[dict(op='copy',path=['battle_slots',str(slot),'current_target'],value_path=['battle','target_priority','default'])],to=following)])
            nodes['cycle.ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['battle','cycle','enabled'],value=True)],end='complete')])
            program['catalog'].append(dict(id='battle.party_entry',auto_start=True,when=dict(path=['battle','party_entered'],value=True),entry='actor.0',nodes=nodes))
            program['source']['character_library']=list(character_library or tuple(dict.fromkeys(party)))
            summary=cls.result_presentation(party_slots,character_library or tuple(dict.fromkeys(party)))
            program['catalog']+=summary['catalog'];program['actions'].update(summary['actions'])
            awards=cls.result_awards(party_slots,targets)
            program['catalog']+=awards['catalog'];program['actions'].update(awards['actions']);program['initial_world']['battle'].update(awards['initial_world']['battle']);program['initial_world']['battle']['results'].update(summary['initial_world']['battle']['results'])
            counter=cls.result_exp_display(party_slots)
            program['catalog']+=counter['catalog'];program['actions'].update(counter['actions']);program['initial_world']['battle']['results'].update(counter['initial_world']['battle']['results'])
            program['initial_world']['battle']['results']['standard_progression']=bool(struct.unpack_from('<H',disc.file(disc.dirs[16]+1),0x22b6)[0]&0x8000)
            progression=cls.result_levels(unpack(RigAssetImporter.parts(disc.file(disc.dirs[18]))[0]))
            program['catalog']+=progression['catalog'];program['actions'].update(progression['actions']);program['initial_world']['battle']['results'].update(progression['initial_world']['battle']['results'])
            drops=cls.result_drops(party_slots,targets)
            program['catalog']+=drops['catalog'];program['actions'].update(drops['actions']);program['initial_world']['battle']['results'].update(drops['initial_world']['battle']['results'])
            ap=cls.result_ap_levels(unpack(RigAssetImporter.parts(disc.file(disc.dirs[18]))[0]))
            program['catalog']+=ap['catalog'];program['actions'].update(ap['actions']);program['initial_world']['battle']['results'].update(ap['initial_world']['battle']['results'])
            program['initial_world']['battle']['results']['advanced_deathblows']=bool(struct.unpack_from('<H',disc.file(disc.dirs[16]+1),0x22b6)[0]&0x4000)
            unlocks=cls.result_unlocks(unpack(RigAssetImporter.parts(disc.file(disc.dirs[18]))[0]),character_library or tuple(dict.fromkeys(party)),party_slots)
            program['catalog']+=unlocks['catalog'];program['actions'].update(unlocks['actions']);program['initial_world']['battle']['results'].update(unlocks['initial_world']['battle']['results'])
            notices=cls.result_notices(party_slots)
            program['catalog']+=notices['catalog'];program['actions'].update(notices['actions']);program['initial_world']['battle']['results'].update(notices['initial_world']['battle']['results'])
            delivery=cls.result_delivery()
            program['catalog']+=delivery['catalog'];program['actions'].update(delivery['actions']);program['initial_world']['battle']['results'].update(delivery['initial_world']['battle']['results'])
            finalize=cls.result_finalize(party_slots,conditions)
            program['catalog']+=finalize['catalog'];program['actions'].update(finalize['actions']);program['initial_world']['battle']['results'].update(finalize['initial_world']['battle']['results'])
            program['initial_world']['battle']['results']['silent_result']=bool(importer.configuration[1]&8)
            lifecycle=cls.result_lifecycle(program['actions'],party_slots)
            program['catalog']+=lifecycle['catalog'];program['initial_world']['battle']['results'].update(lifecycle['initial_world']['battle']['results'])
            # The resident dispatcher treats 0x81 as a reset into Field490.
            # Keep the outcome behind the same playback/death barriers as
            # ordinary turn completion; a newly eligible death is not yet
            # included in deaths.requested until its scheduling flow runs.
            program['catalog'].append(dict(
                id='battle.defeat', auto_start=True, journal_transitions=False,
                when={'all':[
                    dict(path=['battle','defeat','enabled'], value=True),
                    dict(path=['battle','phase'], value='defeat'),
                    dict(path=['battle','action_queue','sequence_completed'], value_path=['battle','action_queue','sequence_requested']),
                    dict(path=['battle','deaths','completed'], value_path=['battle','deaths','requested']),
                    {'not':{'any':new_deaths}},
                    dict(path=['presentation','effects_active'], value=0),
                ]}, entry='return', nodes={'return':dict(transitions=[dict(
                    automatic=True, effects=[
                        dict(op='set', path=['battle','results','result_code'], value=0x81),
                        dict(op='set', path=['battle','defeat','return_requested'], value=True),
                        dict(op='set', path=['battle','time_enabled'], value=False),
                        dict(op='set', path=['battle','controls','ready'], value=False),
                    ], commands=[dict(type='battle.script_return', args=dict(result=0x81), **{'await':True})], end='complete',
                )])},
            ))
            program['initial_world']['battle']['defeat']=dict(enabled=False, return_requested=False)
            program['source'].update(progression['source'])
        program['source'].update(attack_data_sha256=hashlib.sha256(data).hexdigest(),drain_attacks=drains,physical_attacks=physicals,player_attack_data_sha256=player_hashes,pending_damage_kinds=sorted(pending),pending_post_attack_rules=False,pending_reaction_and_end_turn_host=True)
        return program

    @staticmethod
    def target_priority(actions,party,targets):
        """Compile retail getEntityToFace's stable rows and first-HP swap.

        Preserve the priority list as well as its first entry: directional
        target selection uses the resulting order for distance ties.
        """
        from copy import deepcopy
        party=tuple(party);targets=tuple(targets);own=['battle','target_priority'];catalog=[]
        for slot in party:
            actor=['battle_slots',str(slot)];nodes={};order=[(same,target) for same in (True,False) for target in targets]
            for index,(same,target) in enumerate(order):
                name=f'collect.{index}';following=f'collect.{index+1}' if index+1<len(order) else 'compare.1' if len(targets)>1 else 'done'
                eligible=deepcopy(actions[f'battle.target.{slot}']['when']['all'][-1]['any'][targets.index(target)]['all'][1:])
                eligible.append(dict(path=actor+['row'],op='eq' if same else 'ne',value_path=['battle_slots',str(target),'row']))
                append=[dict(op='set',path=own+['entries'],target_index_path=own+['count'],value=target),dict(op='set',path=own+['same_row'],target_index_path=own+['count'],value=same),dict(op='add',path=own+['count'],value=1)]
                nodes[name]=dict(transitions=[dict(automatic=True,when={'all':eligible},effects=append,to=following),dict(automatic=True,to=following)])
            for index in range(1,len(targets)):
                name=f'compare.{index}';following=f'compare.{index+1}' if index+1<len(targets) else 'done'
                selected=own+['entries',str(index)];first=own+['entries','0']
                compare={'all':[dict(path=own+['count'],op='gt',value=index),{'any':[dict(path=own+['same_row','0'],value=False),dict(path=own+['same_row',str(index)],value=True)]}]}
                nodes[name]=dict(transitions=[dict(automatic=True,when=compare,effects=[dict(op='copy',path=own+['best'],value_path=['battle_slots'],index_path=first),dict(op='copy',path=own+['candidate'],value_path=['battle_slots'],index_path=selected)],to=name+'.swap'),dict(automatic=True,to=following)])
                nodes[name+'.swap']=dict(transitions=[dict(automatic=True,when=dict(path=own+['candidate','hp'],op='lt',value_path=own+['best','hp']),effects=[dict(op='copy',path=own+['temporary'],value_path=first),dict(op='copy',path=first,value_path=selected),dict(op='copy',path=selected,value_path=own+['temporary'])],to=following),dict(automatic=True,to=following)])
            nodes['done']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['default'],value_path=own+['entries','0'])],end='complete')])
            reset=[dict(op='set',path=own+['entries'],value={str(index):-1 for index in range(12)}),dict(op='set',path=own+['same_row'],value={str(index):False for index in range(12)}),dict(op='set',path=own+['count'],value=0)]
            catalog.append(dict(id=f'battle.target_priority.{slot}',auto_start=True,repeatable=True,journal_transitions=False,entry='collect.0',when={'all':[dict(path=own+['actor'],value=slot),dict(path=own+['requested'],op='gt',value_path=own+['completed'])]},enter=reset,on_end=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],nodes=nodes))
        state=dict(requested=0,completed=0,actor=-1,entries={str(index):-1 for index in range(12)},same_row={str(index):False for index in range(12)},count=0,default=-1,temporary=-1,best={},candidate={})
        return dict(catalog=catalog,initial_world=dict(battle=dict(target_priority=state)),actions={'battle.targets':dict(when={'all':[dict(path=['battle','phase'],value='player'),dict(path=['battle','active_slot'],op='in',value=list(party)),dict(path=['battle','action_queue','sequence_completed'],value_path=['battle','action_queue','sequence_requested'])]},effects=[dict(op='copy',path=own+['actor'],value_path=['battle','active_slot']),dict(op='add',path=own+['requested'],value=1)])})

    @staticmethod
    def player_attack_input(actions,party,targets,loadouts):
        """Own source button edges, attack-menu entry and basic AP commands.

        The encounter linker enables the menu when its playback is installed.
        Input during playback is consumed rather than buffered into later AP.
        Commands reuse the owning capability predicates and effects offline.
        """
        from copy import deepcopy
        party=tuple(party);targets=tuple(targets);own=['battle','controls'];buttons=['input','pressed'];catalog=[];nodes={}
        camera_command=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND)
        nodes['input']=dict(transitions=[dict(automatic=True,when=dict(path=['input','serial'],op='gt',value_path=own+['seen']),effects=[dict(op='copy',path=own+['seen'],value_path=['input','serial'])],to='select')])
        transitions=[]
        for slot in party:
            actor=['battle_slots',str(slot)]
            actions[f'battle.target.{slot}']['effects'] += [dict(op='set',path=own+['menu'],value=5),dict(op='set',path=['battle','target_markers','mask'],value=1),dict(op='math',path=['battle','target_markers','mask'],operator='shift_left',value_path=['battle','selected_target'],bits=16,signed=False)]
            for cost in (1,2,3):actions[f'battle.attack.{slot}.{cost}']['effects'].append(dict(op='copy',path=actor+['current_target'],value_path=['battle','attack_target']))
            defend=deepcopy(actions[f'battle.defend.{slot}'])
            transitions.append(dict(automatic=True,when={'all':[
                dict(path=own+['enabled'],value=True),dict(path=own+['ready'],value=True),dict(path=own+['menu'],value=3),
                dict(path=buttons,op='mask',value=0xb0),{'not':dict(path=buttons,op='mask',value=0xf000)},
                {'any':[dict(path=buttons,op='mask',value=0x20),{'not':dict(path=buttons,op='mask',value=0x40)}]},defend['when'],
            ]},effects=defend['effects'],to='input'))
            escape=deepcopy(actions[f'battle.escape.{slot}'])
            transitions.append(dict(automatic=True,when={'all':[
                dict(path=own+['enabled'],value=True),dict(path=own+['ready'],value=True),dict(path=own+['menu'],value=9),
                dict(path=buttons,op='mask',value=0xb0),{'not':dict(path=buttons,op='mask',value=0xf000)},
                {'any':[dict(path=buttons,op='mask',value=0x20),{'not':dict(path=buttons,op='mask',value=0x40)}]},escape['when'],
            ]},effects=escape['effects'],to='input'))
            items=deepcopy(actions[f'battle.items.open.{slot}'])
            transitions.append(dict(automatic=True,when={'all':[
                dict(path=buttons,op='mask',value=0xb0),{'not':dict(path=buttons,op='mask',value=0xf000)},
                {'any':[dict(path=buttons,op='mask',value=0x20),{'not':dict(path=buttons,op='mask',value=0x40)}]},items['when'],
            ]},effects=items['effects'],to='input'))
            # Source circle-menu routes: primary destination/mask, then the
            # optional alternate reached through the blocked-direction latch.
            # A zero command mask denotes the unconditional Defend position.
            routes={
                1:((7,0x400),(2,0x10),(3,0),(4,0x20,10,0x100)),
                2:((1,0x40,7,0x400),(8,0x10),(3,0),(4,0x20,10,0x100)),
                3:((1,0x40,7,0x400),(2,0x10),(9,0x80),(4,0x20,10,0x100)),
                4:((1,0x40,7,0x400),(2,0x10),(3,0),(10,0x100)),
                7:((1,0x40),(8,0x10),(9,0x80,3,0),(10,0x100,4,0x20)),
                8:((7,0x400,1,0x40),(2,0x10),(9,0x80,3,0),(10,0x100,4,0x20)),
                9:((7,0x400,1,0x40),(8,0x10),(3,0),(10,0x100,4,0x20)),
                10:((7,0x400,1,0x40),(8,0x10),(9,0x80,3,0),(4,0x20)),
            }
            for menu,directions in routes.items():
                for direction,(button,higher) in enumerate(((0x2000,0),(0x4000,0x2000),(0x8000,0x6000),(0x1000,0xe000))):
                    route=directions[direction];destination,disabled=route[:2]
                    key=f'navigate.{slot}.{menu}.{direction}'
                    transitions.append(dict(automatic=True,when={'all':[
                        dict(path=own+['menu_enabled'],value=True),dict(path=own+['ready'],value=True),
                        dict(path=['battle','phase'],value='player'),dict(path=['battle','active_slot'],value=slot),
                        dict(path=['battle','action_queue','sequence_completed'],value_path=['battle','action_queue','sequence_requested']),
                        dict(path=own+['menu'],value=menu),dict(path=buttons,op='mask',value=button),{'not':dict(path=buttons,op='mask',value=higher)},
                    ]},to=key))
                    enabled={'not':dict(path=actor+['commands_enabled'],op='mask',value=disabled)} if disabled else {}
                    choices=[dict(automatic=True,when=enabled,effects=[dict(op='set',path=own+['menu'],value=destination),dict(op='set',path=own+['navigation_armed'],value=0)],to='input')]
                    if len(route)==4:
                        alternate,alternate_disabled=route[2:]
                        alternate_enabled={'not':dict(path=actor+['commands_enabled'],op='mask',value=alternate_disabled)} if alternate_disabled else {}
                        choices += [dict(automatic=True,when={'all':[dict(path=own+['navigation_armed'],value=1),alternate_enabled]},effects=[dict(op='set',path=own+['menu'],value=alternate),dict(op='set',path=own+['navigation_armed'],value=0)],to='input'),dict(automatic=True,when=dict(path=own+['navigation_armed'],value=1),effects=[dict(op='set',path=own+['navigation_armed'],value=0)],to='input'),dict(automatic=True,effects=[dict(op='set',path=own+['navigation_armed'],value=1)],to='input')]
                    else:choices.append(dict(automatic=True,to='input'))
                    nodes[key]=dict(transitions=choices)
            cancel=deepcopy(actions[f'battle.end_attack.{slot}'])
            unused_cancel=deepcopy(cancel['when']);unused_cancel['all']=[condition for condition in unused_cancel['all'] if condition.get('path')!=['battle','formation_committed']]
            unused_cancel['all'].append(dict(path=['battle','formation_committed'],value=False))
            for direction,(button,higher) in enumerate(((0x2000,0),(0x4000,0x2000),(0x8000,0x6000),(0x1000,0xe000))):
                nav=['battle','target_navigation'];key=f'target.{slot}.{direction}'
                transitions.append(dict(automatic=True,when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['ready'],value=True),dict(path=own+['menu'],value=5),dict(path=['battle','formation_committed'],value=False),dict(path=['battle','phase'],value='player'),dict(path=['battle','active_slot'],value=slot),dict(path=['battle','selected_target'],op='gte',value=0),dict(path=buttons,op='mask',value=button),{'not':dict(path=buttons,op='mask',value=higher)}]},effects=[dict(op='copy',path=nav+['order'],value_path=['battle','target_priority','entries']),dict(op='copy',path=nav+['current'],value_path=['battle','selected_target']),dict(op='set',path=nav+['direction'],value=direction),dict(op='add',path=nav+['requested'],value=1),dict(op='set',path=own+['ready'],value=False)],to=key))
                nodes[key]=dict(transitions=[dict(automatic=True,when=dict(path=nav+['completed'],value_path=nav+['requested']),to=key+'.camera')])
                effects=[dict(op='copy',path=['battle','selected_target'],value_path=nav+['selected']),dict(op='set',path=own+['ready'],value=True),dict(op='set',path=own+['camera_actors','0'],value=slot),dict(op='copy',path=own+['camera_actors','1'],value_path=nav+['selected'])]
                effects += [dict(op='set',path=['battle','target_markers','mask'],value=1),dict(op='math',path=['battle','target_markers','mask'],operator='shift_left',value_path=nav+['selected'],bits=16,signed=False)]
                nodes[key+'.camera']=dict(transitions=[dict(automatic=True,when=dict(path=['battle','selected_target'],op='ne',value_path=nav+['selected']),effects=effects,commands=[deepcopy(camera_command)],to='input'),dict(automatic=True,effects=[dict(op='set',path=own+['ready'],value=True)],to='input')])
            transitions.append(dict(automatic=True,when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['ready'],value=True),dict(path=own+['menu'],value=5),dict(path=buttons,op='mask',value=0x40),{'not':dict(path=buttons,op='mask',value=0xf020)},dict(path=['battle','remaining_ap'],value_path=actor+['ap_per_turn']),unused_cancel]},effects=[dict(op='set',path=own+['menu'],value=1),dict(op='set',path=own+['ready'],value=False),dict(op='add',path=own+['cancel_preview_requested'],value=1)],to='input'))
            transitions.append(dict(automatic=True,when={'all':[
                dict(path=own+['enabled'],value=True),dict(path=own+['ready'],value=True),dict(path=own+['menu'],value=5),
                dict(path=buttons,op='mask',value=0x40),{'not':dict(path=buttons,op='mask',value=0xf020)},cancel['when'],
            ]},effects=cancel['effects'],to='input'))
            for kind,cost,button in (('target',0,0xb0),('attack',3,0x20),('attack',1,0x80),('attack',2,0x10)):
                capability=deepcopy(actions[f'battle.target.{slot}' if kind=='target' else f'battle.attack.{slot}.{cost}'])
                pending=[capability]
                while pending:
                    item=pending.pop()
                    if isinstance(item,dict):
                        if item.get('scope')=='facts' and item.get('path')==['target']:item.pop('scope');item['path']=['battle','selected_target']
                        if item.get('scope')=='facts' and item.get('value_path')==['target']:item.pop('scope');item['value_path']=['battle','selected_target']
                        pending.extend(item.values())
                    elif isinstance(item,list):pending.extend(item)
                mask={0:0xf000,3:0xf000,1:0xf060,2:0xf0e0}[cost]
                condition={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['ready'],value=True),dict(path=own+['menu'],value=1 if kind=='target' else 5),dict(path=buttons,op='mask',value=button),{'not':dict(path=buttons,op='mask',value=mask)},capability['when']]}
                if kind=='target':condition['all'].append({'any':[dict(path=buttons,op='mask',value=0x20),{'not':dict(path=buttons,op='mask',value=0x40)}]})
                transitions.append(dict(automatic=True,when=condition,effects=capability['effects'],to='input'))
            # Initialize the menu and default target once per player turn.
            # A still-valid target from this actor's previous committed attack
            # remains selected, matching selectDefaultTarget.
            menu_nodes={'start':dict(transitions=[dict(automatic=True,when=dict(path=actor+['status7c'],op='mask',value=2),effects=[dict(op='set',path=own+['menu'],value=2)],to='targets'),dict(automatic=True,when=dict(path=actor+['commands_enabled'],op='mask',value=0x40),effects=[dict(op='set',path=own+['menu'],value=4)],to='targets'),dict(automatic=True,effects=[dict(op='set',path=own+['menu'],value=1)],to='targets')]),'targets':dict(transitions=[dict(automatic=True,effects=deepcopy(actions['battle.targets']['effects']),to='calculated')]),'calculated':dict(transitions=[dict(automatic=True,when=dict(path=['battle','target_priority','completed'],value_path=['battle','target_priority','requested']),to='remember')])}
            remembered=[]
            for index,target in enumerate(targets):
                eligible=deepcopy(actions[f'battle.target.{slot}']['when']['all'][-1]['any'][index]['all'][1:])
                remembered.append(dict(automatic=True,when={'all':[dict(path=actor+['current_target'],value=target)]+eligible},effects=[dict(op='set',path=['battle','selected_target'],value=target)],to='camera'))
            remembered.append(dict(automatic=True,effects=[dict(op='copy',path=['battle','selected_target'],value_path=['battle','target_priority','default'])],to='camera'));menu_nodes['remember']=dict(transitions=remembered)
            menu_nodes['camera']=dict(transitions=[dict(automatic=True,when=dict(path=['battle','selected_target'],op='gte',value=0),effects=[dict(op='set',path=own+['camera_actors','0'],value=slot),dict(op='copy',path=own+['camera_actors','1'],value_path=['battle','selected_target']),dict(op='set',path=['battle','target_markers','mask'],value=1),dict(op='math',path=['battle','target_markers','mask'],operator='shift_left',value_path=['battle','selected_target'],bits=16,signed=False)],commands=[deepcopy(camera_command)],end='complete'),dict(automatic=True,end='complete')])
            catalog.append(dict(id=f'battle.player_preview_cancel.{slot}',auto_start=True,repeatable=True,journal_transitions=False,entry='restore',when={'all':[dict(path=['battle','active_slot'],value=slot),dict(path=own+['cancel_preview_requested'],op='gt',value_path=own+['cancel_preview_completed'])]},on_end=[dict(op='copy',path=own+['cancel_preview_completed'],value_path=own+['cancel_preview_requested']),dict(op='set',path=own+['ready'],value=True)],nodes={'restore':dict(transitions=[dict(automatic=True,commands=[dict(type='actor.motion_reset',args=dict(actor=str(slot))),dict(type='actor.position',args=dict(actor=str(slot)),args_from=dict(position=actor+['home'])),dict(type='actor.ground',args=dict(actor=str(slot))),dict(type='actor.animation',args=dict(actor=str(slot),animation=1))],end='complete')])}))
            catalog.append(dict(id=f'battle.player_menu.{slot}',auto_start=True,repeatable=True,journal_transitions=False,entry='start',when={'all':[dict(path=own+['menu_enabled'],value=True),dict(path=['battle','phase'],value='player'),dict(path=['battle','active_slot'],value=slot),dict(path=['battle','cycle','turn_requested'],op='gt',value_path=own+['turn_seen'])]},enter=[dict(op='copy',path=own+['turn_seen'],value_path=['battle','cycle','turn_requested']),dict(op='set',path=own+['ready'],value=False),dict(op='set',path=own+['navigation_armed'],value=0)],on_end=[dict(op='set',path=own+['ready'],value=True)],nodes=menu_nodes))
            dirty={'any':[dict(path=own+['rendered_actor'],op='ne',value=slot),dict(path=own+['rendered_menu'],op='ne',value_path=own+['menu']),dict(path=own+['rendered_disabled'],op='ne',value_path=actor+['commands_enabled'])]}
            render_when={'all':[dict(path=own+['menu_enabled'],value=True),dict(path=own+['ready'],value=True),dict(path=['battle','phase'],value='player'),dict(path=['battle','active_slot'],value=slot),dirty]}
            render_effects=[dict(op='copy',path=own+['mapping'],value_path=own+['loadouts'],index_path=actor+['command_loadout']),dict(op='set',path=own+['rendered_actor'],value=slot),dict(op='copy',path=own+['rendered_menu'],value_path=own+['menu']),dict(op='copy',path=own+['rendered_disabled'],value_path=actor+['commands_enabled'])]
            catalog.append(dict(id=f'battle.player_menu.render.{slot}',auto_start=True,repeatable=True,journal_transitions=False,entry='draw',when=render_when,nodes={'draw':dict(transitions=[dict(automatic=True,effects=render_effects,commands=[dict(type='battle.menu',args=dict(key='battle.commands'),args_from=dict(menu=own+['menu'],disabled=actor+['commands_enabled'],mapping=own+['mapping']))],end='complete')])}))
        transitions.append(dict(automatic=True,to='input'));nodes['select']=dict(transitions=transitions)
        catalog.insert(0,dict(id='battle.player_attack_input',auto_start=True,journal_transitions=False,when=dict(path=own+['enabled'],value=True),entry='input',nodes=nodes))
        catalog.append(dict(id='battle.player_menu.close',auto_start=True,repeatable=True,journal_transitions=False,entry='close',when={'all':[dict(path=own+['rendered_actor'],op='gte',value=0),{'any':[dict(path=['battle','phase'],op='ne',value='player'),dict(path=own+['menu_enabled'],value=False)]}]},nodes={'close':dict(transitions=[dict(automatic=True,when=dict(path=['battle','phase'],op='ne',value='player'),effects=[dict(op='set',path=['battle','target_markers','mask'],value=0)],to='hide'),dict(automatic=True,to='hide')]),'hide':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['rendered_actor'],value=-1)],commands=[dict(type='screen.quads.close',args=dict(key='battle.commands'))],end='complete')])}))
        effects=[dict(op='copy',path=buttons,value_path=['input','buttons']),dict(op='math',path=buttons,operator='bit_xor',value=65535,bits=16,signed=False),dict(op='copy',path=['input','buttons'],scope='facts',value_path=['buttons'],bits=16,signed=False),dict(op='math',path=buttons,operator='bit_and',value_path=['input','buttons'],bits=16,signed=False),dict(op='add',path=['input','serial'],value=1)]
        state=dict(enabled=False,seen=0,menu_enabled=False,menu=5,navigation_armed=0,ready=True,turn_seen=0,rendered_actor=-1,rendered_menu=-1,rendered_disabled=-1,cancel_preview_requested=0,cancel_preview_completed=0,mapping=[],loadouts=loadouts,camera_actors={'0':-1,'1':-1})
        return dict(catalog=catalog,initial_world=dict(battle=dict(controls=state,target_markers=dict(mask=0)),input=dict(buttons=0,pressed=0,serial=0)),actions={'input.buttons':dict(when={'all':[dict(scope='facts',path=['buttons'],op='gte',value=0),dict(scope='facts',path=['buttons'],op='lte',value=65535)]},effects=effects)})

    @staticmethod
    def escape(actions,party_slots=range(3)):
        """Translate on-foot Escape, retail 80082504 and 8009a9d0.

        One source random draw decides the attempt. Failure ends this turn;
        success uses the same resource finalizer and returns without rewards.
        """
        from copy import deepcopy
        own=['battle'];attempt=own+['escape'];declared={}
        for slot in party_slots:
            actor=['battle_slots',str(slot)]
            guard=deepcopy(actions[f'battle.defend.{slot}']['when'])
            guard['all'] += [{'not':dict(path=actor+['commands_enabled'],op='mask',value=0x80)},dict(path=attempt+['requested'],value_path=attempt+['completed'])]
            declared[f'battle.escape.{slot}']=dict(when=guard,effects=[dict(op='add',path=attempt+['requested'],value=1),dict(op='set',path=attempt+['actor'],value=slot),dict(op='set',path=attempt+['succeeded'],value=False),dict(op='set',path=own+['phase'],value='escaping'),dict(op='set',path=own+['time_enabled'],value=False),dict(op='set',path=own+['controls','ready'],value=False)])
        roll=[dict(op='random',path=attempt+['roll'],maximum=32767,seed_path=['random_seed']),dict(op='copy',path=attempt+['quotient'],value_path=attempt+['roll']),dict(op='math',path=attempt+['quotient'],operator='div',value=100,bits=32,signed=False),dict(op='math',path=attempt+['quotient'],operator='mul',value=100,bits=32,signed=False),dict(op='math',path=attempt+['roll'],operator='sub',value_path=attempt+['quotient'],bits=32,signed=False)]
        nodes={
            'roll':dict(transitions=[dict(automatic=True,effects=roll,to='outcome')]),
            'outcome':dict(transitions=[dict(automatic=True,when=dict(path=attempt+['roll'],op='lt',value=50),effects=[dict(op='set',path=attempt+['succeeded'],value=True),dict(op='set',path=attempt+['stage'],value='finalizing'),dict(op='set',path=own+['phase'],value='escaped'),dict(op='set',path=own+['cycle','result'],value='escaped'),dict(op='set',path=own+['results','result_code'],value=0x40),dict(op='set',path=own+['results','finalize_requested'],value=True)],to='finalized'),dict(automatic=True,effects=[dict(op='set',path=attempt+['stage'],value='failed'),dict(op='set',path=own+['phase'],value='player'),dict(op='copy',path=own+['cycle','turn_completed'],value_path=own+['cycle','turn_requested'])],end='complete')]),
            'finalized':dict(transitions=[dict(automatic=True,when=dict(path=own+['results','finalized'],value=True),effects=[dict(op='set',path=attempt+['stage'],value='returning')],commands=[dict(type='battle.script_return',args=dict(result=0x40),**{'await':True})],end='complete')]),
        }
        flow=dict(id='battle.escape',auto_start=True,repeatable=True,journal_transitions=False,when={'all':[dict(path=attempt+['requested'],op='gt',value_path=attempt+['completed']),dict(path=own+['phase'],value='escaping')]},entry='roll',enter=[dict(op='set',path=attempt+['stage'],value='rolling')],on_end=[dict(op='copy',path=attempt+['completed'],value_path=attempt+['requested'])],nodes=nodes)
        return dict(catalog=[flow],initial_world=dict(battle=dict(escape=dict(requested=0,completed=0,actor=-1,roll=0,quotient=0,succeeded=False,stage='idle'))),actions=declared)

    @staticmethod
    def result_presentation(party_slots=range(3),character_library=(0,2)):
        """Present live Result rows through shared quads, with original assets.

        This is presentation only. Progression remains in the canonical actor
        records and the Result rules decide when those records change.
        """
        own=['battle','results'];nodes={}
        slots=tuple(party_slots)
        for index,slot in enumerate(slots):
            following=f'slot.{slots[index+1]}' if index+1<len(slots) else 'done'
            actor=['battle_slots',str(slot)];display=own+['display',str(slot)];choices=[];snapshots=[]
            for character in character_library:
                guard={'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['character'],value=character)]}
                fields={name:display+[name] for name in ('character','hp','max_hp','ep','max_ep','level','physical_exp')}
                fields['gain']=display+['physical_gain']
                choices.append(dict(automatic=True,when=guard,commands=[dict(type='battle.result_summary',args=dict(key=f'battle.result.summary.{slot}',slot=slot),args_from=fields)],to=following))
                snapshots.append(dict(automatic=True,when=guard,effects=[dict(op='set',path=display+['filled'],value=True)]+[dict(op='copy',path=display+[name],value_path=actor+[name]) for name in ('character','hp','max_hp','ep','max_ep','level','ether_level','physical_exp','ether_exp','attack','hit','defence','evade','ether','ether_defence','agility','abilities_0','abilities_1','abilities_2','abilities_3')]+[dict(op='copy',path=display+[name+'_before'],value_path=actor+[name]) for name in ('level','ether_level')]+[dict(op='copy',path=display+[track+'_gain'],value_path=own+['gains',str(character),track]) for track in ('physical','ether')],to=f'snapshot.{slots[index+1]}' if index+1<len(slots) else 'snapshot.done'))
            snapshots.append(dict(automatic=True,effects=[dict(op='set',path=display+['filled'],value=False)],to=f'snapshot.{slots[index+1]}' if index+1<len(slots) else 'snapshot.done'))
            nodes[f'snapshot.{slot}']=dict(transitions=snapshots)
            choices.append(dict(automatic=True,commands=[dict(type='screen.quads.close',args=dict(key=f'battle.result.summary.{slot}'))],to=following))
            nodes[f'slot.{slot}']=dict(transitions=choices)
        nodes['snapshot.done']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['display_initialized'],value=True)],end='complete')])
        nodes['done']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['summary_completed'],value_path=own+['summary_requested'])],end='complete')])
        snapshot=dict(id='battle.results.display.snapshot',auto_start=True,journal_transitions=False,when=dict(path=own+['display_requested'],value=True),entry=f'snapshot.{slots[0]}',nodes={key:node for key,node in nodes.items() if key.startswith('snapshot.')})
        summary=dict(id='battle.results.summary.draw',auto_start=True,repeatable=True,journal_transitions=False,when={'all':[dict(path=own+['display_initialized'],value=True),dict(path=own+['summary_requested'],op='gt',value_path=own+['summary_completed'])]},entry=f'slot.{slots[0]}',nodes={key:node for key,node in nodes.items() if not key.startswith('snapshot.')})
        commands=[dict(type='screen.quads.close',args=dict(key=f'battle.result.summary.{slot}')) for slot in slots]
        commands.append(dict(type='screen.quads.close',args=dict(key='battle.result.progression')))
        commands.append(dict(type='screen.quads.close',args=dict(key='battle.result.notice')))
        commands.append(dict(type='battle.result_rewards',args=dict(key='battle.result.rewards'),args_from=dict(gold=own+['gold'],total_gold=own+['gold_after'],order=own+['reward_order'],rows=own+['reward_rows'])))
        rewards=dict(id='battle.results.rewards.draw',auto_start=True,repeatable=True,journal_transitions=False,when=dict(path=own+['rewards_requested'],op='gt',value_path=own+['rewards_completed']),entry='draw',nodes={'draw':dict(transitions=[dict(automatic=True,commands=commands,effects=[dict(op='copy',path=own+['rewards_completed'],value_path=own+['rewards_requested'])],end='complete')])})
        progression_nodes={}
        for slot in slots:
            actor=['battle_slots',str(slot)]
            progression_nodes[str(slot)]=dict(automatic=True,when={'all':[dict(path=own+['progression_slot'],value=slot),dict(path=actor+['filled'],value=True)]},commands=[dict(type='screen.quads.close',args=dict(key='battle.result.notice')),dict(type='battle.result_progression',args=dict(key='battle.result.progression',slot=slot),args_from=dict(character=actor+['character'],before=own+['display',str(slot)],after=actor))],effects=[dict(op='copy',path=own+['progression_completed'],value_path=own+['progression_requested'])],end='complete')
        progression=dict(id='battle.results.progression.draw',auto_start=True,repeatable=True,journal_transitions=False,when=dict(path=own+['progression_requested'],op='gt',value_path=own+['progression_completed']),entry='draw',nodes={'draw':dict(transitions=list(progression_nodes.values()))})
        notice=dict(id='battle.results.notice.draw',auto_start=True,repeatable=True,journal_transitions=False,when=dict(path=own+['notice_draw_requested'],op='gt',value_path=own+['notice_draw_completed']),entry='draw',nodes={'draw':dict(transitions=[dict(automatic=True,commands=[dict(type='screen.quads.close',args=dict(key='battle.result.progression')),dict(type='battle.result_notice',args=dict(key='battle.result.notice'),args_from={name:own+['notice_current',name] for name in ('slot','character','kind','ability')})],effects=[dict(op='copy',path=own+['notice_draw_completed'],value_path=own+['notice_draw_requested'])],end='complete')])})
        return dict(catalog=[snapshot,summary,rewards,progression,notice],initial_world=dict(battle=dict(results=dict(summary_requested=0,summary_completed=0,rewards_requested=0,rewards_completed=0,progression_requested=0,progression_completed=0,progression_slot=-1,notice_draw_requested=0,notice_draw_completed=0,notice_current={},display_requested=False,display_initialized=False,display={str(slot):dict(filled=False,physical_done=False,ether_done=False,**{name:0 for name in ('character','hp','max_hp','ep','max_ep','level','ether_level','level_before','ether_level_before','physical_exp','ether_exp','physical_gain','ether_gain','attack','hit','defence','evade','ether','ether_defence','agility','abilities_0','abilities_1','abilities_2','abilities_3')}) for slot in slots}))),actions={'battle.snapshot_result_display':dict(when={'all':[dict(path=own+['ready'],value=True),dict(path=own+['display_requested'],value=False)]},effects=[dict(op='set',path=own+['display_requested'],value=True)]),'battle.show_result_notice':dict(when={'all':[dict(path=own+['notices_ready'],value=True),dict(path=own+['notice_index'],op='lt',value_path=own+['notice_count'])]},effects=[dict(op='copy',path=own+['notice_current'],value_path=own+['notices'],index_path=own+['notice_index']),dict(op='add',path=own+['notice_index'],value=1),dict(op='add',path=own+['notice_draw_requested'],value=1)]),'battle.show_result_summary':dict(when=dict(path=own+['ready'],value=True),effects=[dict(op='set',path=own+['display_requested'],value=True),dict(op='add',path=own+['summary_requested'],value=1)]),'battle.show_result_rewards':dict(when=dict(path=own+['delivered'],value=True),effects=[dict(op='add',path=own+['rewards_requested'],value=1)]),'battle.show_result_progression':dict(when={'all':[dict(path=own+['levels_applied'],value=True),dict(path=own+['display_initialized'],value=True),{'any':[{'all':[dict(scope='facts',path=['slot'],value=slot),dict(path=['battle_slots',str(slot),'filled'],value=True)]} for slot in slots]}]},effects=[dict(op='copy',path=own+['progression_slot'],scope='facts',value_path=['slot']),dict(op='add',path=own+['progression_requested'],value=1)])})

    @staticmethod
    def result_lifecycle(actions,party_slots=range(3)):
        """Drive the ordinary Result UI and return through native WoL flows.

        Reuse the declared stage effects. No game callback executes this state
        machine, computes rewards, or advances a presentation page.
        """
        from copy import deepcopy
        own=['battle','results'];life=own+['lifecycle'];slots=tuple(party_slots);nodes={}
        stages=(('awards','battle.prepare_results','ready'),('snapshot','battle.snapshot_result_display','display_initialized'),('gold','battle.commit_result_gold','gold_committed'),('levels','battle.apply_result_levels','levels_applied'),('unlocks','battle.apply_result_unlocks','unlocks_applied'),('ap','battle.apply_result_ap_levels','ap_levels_applied'),('drops','battle.prepare_result_drops','drops_ready'),('notices','battle.prepare_result_notices','notices_ready'))
        for index,(name,action,flag) in enumerate(stages):
            nodes[name]=dict(transitions=[dict(automatic=True,when=deepcopy(actions[action]['when']),effects=deepcopy(actions[action]['effects']),to=name+'.ready')])
            nodes[name+'.ready']=dict(transitions=[dict(automatic=True,when=dict(path=own+[flag],value=True),to=stages[index+1][0] if index+1<len(stages) else 'presentation')])
        nodes['presentation']=dict(transitions=[dict(automatic=True,when=dict(path=own+['silent_result'],value=True),to='delivery'),dict(automatic=True,effects=deepcopy(actions['battle.show_result_summary']['effects']),to='summary.drawn')])
        nodes['summary.drawn']=dict(transitions=[dict(automatic=True,when=dict(path=own+['summary_completed'],value_path=own+['summary_requested']),effects=[dict(op='set',path=life+['stage'],value='summary_warmup')],commands=[dict(type='wait',args=dict(ticks=6),**{'await':True})],to='summary.ready')])
        nodes['summary.ready']=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','battle.results.lifecycle']),effects=[dict(op='set',path=life+['stage'],value='summary_wait'),dict(op='copy',path=life+['input_seen'],value_path=['input','serial'])],to='summary.input')])
        confirm={'all':[dict(path=['input','serial'],op='gt',value_path=life+['input_seen']),dict(path=['input','pressed'],op='mask',value=0x20)]}
        consume=[dict(op='copy',path=life+['input_seen'],value_path=['input','serial'])]
        nodes['summary.input']=dict(transitions=[dict(automatic=True,when=confirm,effects=deepcopy(actions['battle.start_result_countup']['effects'])+consume+[dict(op='set',path=life+['stage'],value='countup')],to='countup')])
        nodes['countup']=dict(transitions=[dict(automatic=True,when=dict(path=own+['countup_complete'],value=True),to='summary.final.ready'),dict(automatic=True,when=confirm,effects=deepcopy(actions['battle.skip_result_countup']['effects'])+consume,to='countup.skipped')])
        nodes['countup.skipped']=dict(transitions=[dict(automatic=True,when=dict(path=own+['countup_complete'],value=True),to='summary.final.ready')])
        nodes['summary.final.ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=life+['stage'],value='summary_final_wait')]+consume,to='summary.final.input')])
        nodes['summary.final.input']=dict(transitions=[dict(automatic=True,when=confirm,effects=consume,to='slot.choose')])
        nodes['slot.choose']=dict(transitions=[dict(automatic=True,when=dict(path=life+['slot'],value=slot),to=f'slot.{slot}') for slot in slots]+[dict(automatic=True,to='delivery')])
        for slot in slots:
            actor=['battle_slots',str(slot)]
            nodes[f'slot.{slot}']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['level'],op='ne',value_path=own+['display',str(slot),'level_before'])]},to='progression.show'),dict(automatic=True,to='notice.peek')])
        # Bind the progression capability's slot parameter to the native loop
        # cursor at compile time; its other guards/effects remain authoritative.
        progression=deepcopy(actions['battle.show_result_progression']);pending=[progression['when']]
        while pending:
            condition=pending.pop()
            if condition.get('scope')=='facts' and condition.get('path')==['slot']:condition.pop('scope');condition['path']=life+['slot']
            for key in ('all','any'):pending.extend(condition.get(key,[]))
        for effect in progression['effects']:
            if effect.get('scope')=='facts' and effect.get('value_path')==['slot']:effect['scope']='world';effect['value_path']=life+['slot']
        nodes['progression.show']=dict(transitions=[dict(automatic=True,when=progression['when'],effects=progression['effects'],to='progression.drawn')])
        nodes['progression.drawn']=dict(transitions=[dict(automatic=True,when=dict(path=own+['progression_completed'],value_path=own+['progression_requested']),effects=[dict(op='set',path=life+['stage'],value='progression_wait')]+consume,to='progression.input')])
        nodes['progression.input']=dict(transitions=[dict(automatic=True,when=confirm,effects=consume,to='notice.peek')])
        nodes['notice.peek']=dict(transitions=[dict(automatic=True,when=dict(path=own+['notice_index'],op='lt',value_path=own+['notice_count']),effects=[dict(op='copy',path=life+['next_notice'],value_path=own+['notices'],index_path=own+['notice_index'])],to='notice.slot'),dict(automatic=True,to='slot.advance')])
        nodes['notice.slot']=dict(transitions=[dict(automatic=True,when=dict(path=life+['next_notice','slot'],value_path=life+['slot']),effects=deepcopy(actions['battle.show_result_notice']['effects']),to='notice.drawn'),dict(automatic=True,to='slot.advance')])
        nodes['notice.drawn']=dict(transitions=[dict(automatic=True,when=dict(path=own+['notice_draw_completed'],value_path=own+['notice_draw_requested']),effects=[dict(op='set',path=life+['stage'],value='notice_wait')]+consume,to='notice.input')])
        nodes['notice.input']=dict(transitions=[dict(automatic=True,when=confirm,effects=consume,to='notice.peek')])
        nodes['slot.advance']=dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=life+['slot'],value=1)],to='slot.choose')])
        nodes['delivery']=dict(transitions=[dict(automatic=True,when=deepcopy(actions['battle.deliver_results']['when']),effects=deepcopy(actions['battle.deliver_results']['effects']),to='delivery.ready')])
        nodes['delivery.ready']=dict(transitions=[dict(automatic=True,when=dict(path=own+['delivered'],value=True),to='rewards.select')])
        nodes['rewards.select']=dict(transitions=[dict(automatic=True,when=dict(path=own+['silent_result'],value=True),to='finalize'),dict(automatic=True,effects=deepcopy(actions['battle.show_result_rewards']['effects']),to='rewards.drawn')])
        nodes['rewards.drawn']=dict(transitions=[dict(automatic=True,when=dict(path=own+['rewards_completed'],value_path=own+['rewards_requested']),effects=[dict(op='set',path=life+['stage'],value='rewards_wait')]+consume,to='rewards.input')])
        nodes['rewards.input']=dict(transitions=[dict(automatic=True,when=confirm,effects=consume,to='finalize')])
        nodes['finalize']=dict(transitions=[dict(automatic=True,when=deepcopy(actions['battle.finalize_results']['when']),effects=deepcopy(actions['battle.finalize_results']['effects']),to='finalize.ready')])
        close=[dict(type='screen.quads.close',args=dict(key=key)) for key in [*(f'battle.result.summary.{slot}' for slot in slots),'battle.result.progression','battle.result.notice','battle.result.rewards']]
        handoff=dict(type='battle.script_return',args={},args_from=dict(result=own+['result_code']),**{'await':True})
        nodes['finalize.ready']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['finalized'],value=True),dict(path=own+['silent_result'],value=True)]},effects=[dict(op='set',path=life+['stage'],value='returning')],commands=[handoff],end='complete'),dict(automatic=True,when=dict(path=own+['finalized'],value=True),effects=[dict(op='set',path=life+['stage'],value='returning')],commands=close+[handoff],end='complete')])
        flow=dict(id='battle.results.lifecycle',auto_start=True,journal_transitions=False,when={'all':[dict(path=life+['enabled'],value=True),dict(path=['battle','phase'],value='victory')]},entry='awards',enter=[dict(op='set',path=life+['stage'],value='preparing')],nodes=nodes)
        return dict(catalog=[flow],initial_world=dict(battle=dict(results=dict(lifecycle=dict(enabled=False,stage='idle',input_seen=0,slot=slots[0],next_notice={})))))

    @staticmethod
    def result_notices(party_slots=range(3)):
        """Enumerate Result 801e0acc notices, primary then Ether, MSB first.

        Only newly set bits in the two source learned-ability words generate
        notices. Derived combat words are not separate learned abilities.
        """
        own=['battle','results'];nodes={};slots=tuple(party_slots)
        for index,slot in enumerate(slots):
            actor=['battle_slots',str(slot)];before=own+['display',str(slot)];following=f'slot.{slots[index+1]}' if index+1<len(slots) else 'ready'
            nodes[f'slot.{slot}']=dict(transitions=[dict(automatic=True,when=dict(path=actor+['filled'],value=True),to=f'{slot}.0.0'),dict(automatic=True,to=following)])
            for kind in (0,1):
                for bit in range(16):
                    mask=1<<(15-bit);next_node=f'{slot}.{kind}.{bit+1}' if bit<15 else f'{slot}.1.0' if kind==0 else following
                    fresh={'all':[dict(path=actor+[f'abilities_{kind}'],op='mask',value=mask),{'not':dict(path=before+[f'abilities_{kind}'],op='mask',value=mask)}]}
                    effects=[dict(op='set',path=own+['notice_candidate'],value=dict(slot=slot,kind=kind,ability=bit)),dict(op='copy',path=own+['notice_candidate','character'],value_path=actor+['character']),dict(op='array_add',path=own+['notices'],value_path=own+['notice_candidate'],maximum_count=32*len(slots)),dict(op='add',path=own+['notice_count'],value=1)]
                    nodes[f'{slot}.{kind}.{bit}']=dict(transitions=[dict(automatic=True,when=fresh,effects=effects,to=next_node),dict(automatic=True,to=next_node)])
        nodes['ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['notices_ready'],value=True)],end='complete')])
        state=dict(notice_preparation_requested=False,notices_ready=False,notices=[],notice_count=0,notice_index=0,notice_candidate={})
        return dict(catalog=[dict(id='battle.results.notices.prepare',auto_start=True,when=dict(path=own+['notice_preparation_requested'],value=True),entry=f'slot.{slots[0]}',nodes=nodes)],initial_world=dict(battle=dict(results=state)),actions={'battle.prepare_result_notices':dict(when={'all':[dict(path=own+['unlocks_applied'],value=True),dict(path=own+['display_initialized'],value=True),dict(path=own+['notice_preparation_requested'],value=False)]},effects=[dict(op='set',path=own+['notice_preparation_requested'],value=True)])})

    @staticmethod
    def result_exp_display(party_slots=range(3),clock_path=('presentation','actor_tick')):
        """Translate the central Result display counter at 8008a818..8008a99c.

        The saved UI totals advance one point per source update. They are never
        a second gameplay EXP owner. Confirm takes the original finish path.
        """
        own=['battle','results'];nodes={};slots=tuple(party_slots)
        nodes['check']=dict(transitions=[dict(automatic=True,when=dict(path=own+['countup_skip'],value=True),to='finish'),dict(automatic=True,to=f'slot.{slots[0]}')])
        finished=[];settle=[]
        for index,slot in enumerate(slots):
            display=own+['display',str(slot)];actor=['battle_slots',str(slot)];prefix=f'slot.{slot}';following=f'slot.{slots[index+1]}' if index+1<len(slots) else 'complete.check'
            nodes[prefix]=dict(transitions=[dict(automatic=True,when=dict(path=display+['filled'],value=True),to=prefix+'.physical'),dict(automatic=True,to=following)])
            for track,next_step in (('physical',prefix+'.ether'),('ether',following)):
                nodes[prefix+'.'+track]=dict(transitions=[dict(automatic=True,when=dict(path=display+[track+'_done'],value=True),to=next_step),dict(automatic=True,when=dict(path=display+[track+'_gain'],value=0),effects=[dict(op='set',path=display+[track+'_done'],value=True)],to=next_step),dict(automatic=True,effects=[dict(op='math',path=display+[track+'_gain'],operator='sub',value=1,bits=32,signed=False),dict(op='math',path=display+[track+'_exp'],operator='add',value=1,bits=32,signed=False)],to=next_step)])
            finished.append({'any':[dict(path=display+['filled'],value=False),{'all':[dict(path=display+['physical_done'],value=True),{'any':[dict(path=own+['standard_progression'],value=True),dict(path=display+['ether_done'],value=True)]}]}]})
            settle.append(dict(automatic=True,when=dict(path=display+['filled'],value=True),effects=[dict(op='copy',path=display+[name],value_path=actor+[name]) for name in ('physical_exp','ether_exp','level')]+[dict(op='set',path=display+[track+'_gain'],value=0) for track in ('physical','ether')],to=f'finish.{index+1}'))
            nodes[f'finish.{index}']=dict(transitions=[settle[-1],dict(automatic=True,to=f'finish.{index+1}')])
        nodes['complete.check']=dict(transitions=[dict(automatic=True,when={'all':finished},to='finish'),dict(automatic=True,effects=[dict(op='add',path=own+['summary_requested'],value=1)],end='complete')])
        nodes['finish']=dict(transitions=[dict(automatic=True,to='finish.0')])
        nodes[f'finish.{len(slots)}']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['countup_running'],value=False),dict(op='set',path=own+['countup_complete'],value=True),dict(op='add',path=own+['summary_requested'],value=1)],end='complete')])
        guard={'all':[dict(path=own+['countup_running'],value=True),{'any':[dict(path=list(clock_path),op='ne',value_path=own+['countup_seen']),dict(path=own+['countup_skip'],value=True)]}]}
        flow=dict(id='battle.results.exp.display',auto_start=True,repeatable=True,journal_transitions=False,when=guard,entry='check',enter=[dict(op='copy',path=own+['countup_seen'],value_path=list(clock_path))],nodes=nodes)
        start={'all':[dict(path=own+['levels_applied'],value=True),dict(path=own+['display_initialized'],value=True),dict(path=own+['countup_requested'],value=False)]}
        return dict(catalog=[flow],initial_world=dict(battle=dict(results=dict(countup_requested=False,countup_running=False,countup_complete=False,countup_skip=False,countup_seen=0))),actions={'battle.start_result_countup':dict(when=start,effects=[dict(op='set',path=own+['countup_requested'],value=True),dict(op='set',path=own+['countup_running'],value=True),dict(op='copy',path=own+['countup_seen'],value_path=list(clock_path))]),'battle.skip_result_countup':dict(when=dict(path=own+['countup_running'],value=True),effects=[dict(op='set',path=own+['countup_skip'],value=True)])})

    @staticmethod
    def result_awards(party_slots=range(3), enemy_slots=range(3,11)):
        """Prepare retail Result totals and EXP gains without committing progression.

        US Result 801e2280/801e2acc/801e2eb0. The owning Result transaction
        commits these prepared awards only after growth, unlocks and drops are
        resolved. This phase neither returns to the field nor copies actors.
        """
        party_slots=tuple(party_slots);enemy_slots=tuple(enemy_slots)
        own=['battle','results'];nodes={}
        eligible={'all':[{'not':dict(path=own+['result_code'],op='mask',value=0xc0)},dict(path=own+['result_code'],op='ne',value=0x21),dict(path=own+['cancelled'],value=False),dict(path=own+['exit_mode'],op='ne',value=3)]}
        nodes['eligible']=dict(transitions=[dict(automatic=True,when=eligible,to='enemy.0'),dict(automatic=True,to='ready')])
        for index,slot in enumerate(enemy_slots):
            actor=['battle_slots',str(slot)];following=f'enemy.{index+1}' if index+1<len(enemy_slots) else 'gold'
            guard={'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['reward_excluded'],value=False),dict(path=actor+['reward_visual_excluded'],value=False),dict(path=actor+['status7c'],op='mask',value=0x8000)]}
            nodes[f'enemy.{index}']=dict(transitions=[dict(automatic=True,when=guard,effects=[dict(op='math',path=own+['exp'],operator='add',value_path=actor+['exp_reward'],bits=32,signed=False),dict(op='math',path=own+['gold'],operator='add',value_path=actor+['gold_reward'],bits=32,signed=False),dict(op='math',path=own+['enemy_mask'],operator='bit_or',value=1<<(slot-3),bits=16,signed=False)],to=following),dict(automatic=True,to=following)])
        nodes['gold']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['gold_after'],value_path=['gold']),dict(op='math',path=own+['gold_after'],operator='add',value_path=own+['gold'],bits=32,signed=False)],to='gold.cap')])
        nodes['gold.cap']=dict(transitions=[dict(automatic=True,when=dict(path=own+['gold_after'],op='gt',value=9999999),effects=[dict(op='set',path=own+['gold_after'],value=9999999)],to='adjust'),dict(automatic=True,to='adjust')])
        nodes['adjust']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['adjustment'],value_path=own+['exp']),dict(op='math',path=own+['adjustment'],operator='div',value=4,bits=32,signed=False),dict(op='math',path=own+['adjustment'],operator='mul',value_path=own+['quarter_step'],bits=32,signed=True),dict(op='copy',path=own+['adjusted_exp'],value_path=own+['exp']),dict(op='math',path=own+['adjusted_exp'],operator='sub',value_path=own+['adjustment'],bits=32,signed=False)],to='survivor.0')])
        for index,slot in enumerate(party_slots):
            actor=['battle_slots',str(slot)];following=f'survivor.{index+1}' if index+1<len(party_slots) else 'shares'
            live={'all':[dict(path=actor+['filled'],value=True),{'not':dict(path=actor+['status7c'],op='mask',value=0xc000)}]}
            nodes[f'survivor.{index}']=dict(transitions=[dict(automatic=True,when=live,effects=[dict(op='add',path=own+['survivors'],value=1)],to=following),dict(automatic=True,to=following)])
        nodes['shares']=dict(transitions=[dict(automatic=True,when=dict(path=own+['survivors'],op='gt',value=0),effects=[dict(op='copy',path=own+['active_share'],value_path=own+['adjusted_exp']),dict(op='math',path=own+['active_share'],operator='div',value_path=own+['survivors'],bits=32,signed=False),dict(op='copy',path=own+['bench_share'],value_path=own+['adjusted_exp']),dict(op='math',path=own+['bench_share'],operator='div',value=3,bits=32,signed=False),dict(op='math',path=own+['bench_share'],operator='mul',value=3,bits=32,signed=False),dict(op='math',path=own+['bench_share'],operator='div',value=4,bits=32,signed=False)],to='character.0'),dict(automatic=True,to='ready')])
        for character in range(11):
            gains=own+['gains',str(character)];following=f'character.{character+1}' if character<10 else 'ready'
            choices=[]
            for slot in party_slots:
                actor=['battle_slots',str(slot)];prefix=f'character.{character}.slot.{slot}'
                choices.append(dict(automatic=True,when={'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['character'],value=character)]},to=prefix))
                nodes[prefix]=dict(transitions=[dict(automatic=True,when={'not':dict(path=actor+['status7c'],op='mask',value=0xc000)},effects=[dict(op='set',path=gains+['eligible'],value=True),dict(op='copy',path=own+['physical_weight'],value_path=actor+['physical_exp_weight']),dict(op='copy',path=own+['ether_weight'],value_path=actor+['ether_exp_weight'])],to=prefix+'.physical_weight'),dict(automatic=True,to=following)])
                for weight,next_step in (('physical_weight','ether_weight'),('ether_weight','split')):
                    nodes[prefix+'.'+weight]=dict(transitions=[dict(automatic=True,when=dict(path=own+[weight],op='lt',value=2),effects=[dict(op='set',path=own+[weight],value=1)],to=prefix+'.'+next_step),dict(automatic=True,to=prefix+'.'+next_step)])
                effects=[dict(op='copy',path=own+['weight_sum'],value_path=own+['physical_weight']),dict(op='math',path=own+['weight_sum'],operator='add',value_path=own+['ether_weight'],bits=32,signed=False)]
                for track in ('physical','ether'):
                    effects += [dict(op='copy',path=gains+[track],value_path=own+['active_share']),dict(op='math',path=gains+[track],operator='mul',value_path=own+[track+'_weight'],bits=32,signed=False),dict(op='math',path=gains+[track],operator='div',value_path=own+['weight_sum'],bits=32,signed=False)]
                nodes[prefix+'.split']=dict(transitions=[dict(automatic=True,effects=effects,to=prefix+'.standard')])
                nodes[prefix+'.standard']=dict(transitions=[dict(automatic=True,when=dict(path=own+['standard_progression'],value=True),effects=[dict(op='copy',path=gains+[track],value_path=own+['active_share']) for track in ('physical','ether')],to=prefix+'.physical_floor'),dict(automatic=True,to=prefix+'.physical_floor')])
                for track,next_step in (('physical','ether_floor'),('ether','hercules')):
                    nodes[prefix+'.'+track+'_floor']=dict(transitions=[dict(automatic=True,when=dict(path=gains+[track],value=0),effects=[dict(op='set',path=gains+[track],value=1)],to=prefix+'.'+next_step),dict(automatic=True,to=prefix+'.'+next_step)])
                effects=[]
                for track in ('physical','ether'):
                    effects += [dict(op='copy',path=own+['bonus'],value_path=gains+[track]),dict(op='math',path=own+['bonus'],operator='div',value=2,bits=32,signed=False),dict(op='math',path=gains+[track],operator='add',value_path=own+['bonus'],bits=32,signed=False)]
                nodes[prefix+'.hercules']=dict(transitions=[dict(automatic=True,when=dict(path=actor+['status32'],op='mask',value=0x2000),effects=effects,to=prefix+'.ether_bonus'),dict(automatic=True,to=prefix+'.ether_bonus')])
                nodes[prefix+'.ether_bonus']=dict(transitions=[dict(automatic=True,when=dict(path=actor+['status32'],op='mask',value=0x1000),effects=[dict(op='copy',path=own+['bonus'],value_path=gains+['ether']),dict(op='math',path=own+['bonus'],operator='div',value=2,bits=32,signed=False),dict(op='math',path=gains+['ether'],operator='add',value_path=own+['bonus'],bits=32,signed=False)],to=following),dict(automatic=True,to=following)])
            choices.append(dict(automatic=True,effects=[dict(op='set',path=gains+['eligible'],value=True)]+[dict(op='copy',path=gains+[track],value_path=own+['bench_share']) for track in ('physical','ether')],to=following))
            nodes[f'character.{character}']=dict(transitions=choices)
        nodes['ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['ready'],value=True)],end='complete')])
        state=dict(requested=False,ready=False,result_code=1,cancelled=False,exit_mode=0,quarter_step=0,standard_progression=True,exp=0,gold=0,gold_after=0,enemy_mask=0,adjustment=0,adjusted_exp=0,survivors=0,active_share=0,bench_share=0,physical_weight=0,ether_weight=0,weight_sum=0,bonus=0,gains={str(character):dict(physical=0,ether=0,eligible=False) for character in range(11)})
        flow=dict(id='battle.result_awards',auto_start=True,entry='eligible',when=dict(path=own+['requested'],value=True),nodes=nodes)
        return dict(catalog=[flow],initial_world=dict(battle=dict(results=state)),actions={'battle.prepare_results':dict(when={'all':[dict(path=own+['requested'],value=False),dict(path=['battle','phase'],value='victory')]},effects=[dict(op='set',path=own+['requested'],value=True)])})

    @staticmethod
    def result_levels(resource):
        """Translate Result 801e308c..801e3a18 growth into native mutations.

        Awards are prepared separately. Only original disc tables are installed;
        RNG, thresholds and every crossed level execute in the engine.
        """
        import hashlib
        import struct
        if len(resource)<0xbac+200*4:raise ValueError('Truncated Result progression table.')
        offsets=dict(max_hp=0xb8,attack=0xbc,defence=0xbe,hit=0xc0,evade=0xc2,ether=0xc4,ether_defence=0xc6,max_ep=0xc8)
        profiles={str(character):{stat+'_'+band:struct.unpack_from('<'+('H' if stat=='max_hp' else 'B'),resource,character*0x110+offset+shift)[0] for stat,offset in offsets.items() for band,shift in (('below',0),('above',2 if stat=='max_hp' else 1))} for character in range(11)}
        thresholds={str(level):struct.unpack_from('<I',resource,0xbac+level*4)[0] for level in range(200)}
        own=['battle','results'];scratch=own+['growth_work'];nodes={}
        for character in range(11):
            actor=['actors',str(character)];gain=own+['gains',str(character)];prefix=f'character.{character}';following=f'character.{character+1}' if character<10 else 'ready'
            nodes[prefix]=dict(transitions=[dict(automatic=True,when=dict(path=gain+['eligible'],value=True),effects=[dict(op='copy',path=scratch+['profile'],value_path=own+['growth_profiles'],index_path=actor+['command_loadout'])],to=prefix+'.physical'),dict(automatic=True,to=following)])
            for track,level,stats in (('physical','level',('max_hp','attack','defence','hit','evade')),('ether','ether_level',('max_ep','ether','ether_defence'))):
                stem=prefix+'.'+track;following_track=prefix+'.ether' if track=='physical' else following;remaining=actor+[track+'_exp_remaining']
                nodes[stem]=dict(transitions=[dict(automatic=True,effects=[dict(op='math',path=actor+[track+'_exp'],operator='add',value_path=gain+[track],bits=32,signed=False),dict(op='copy',path=scratch+['gain'],value_path=gain+[track])],to=stem+'.cap_entry')])
                nodes[stem+'.cap_entry']=dict(transitions=[dict(automatic=True,when=dict(path=actor+[level],value=99),effects=[dict(op='set',path=scratch+['gain'],value=0)],to=stem+'.subtract'),dict(automatic=True,to=stem+'.subtract')])
                nodes[stem+'.subtract']=dict(transitions=[dict(automatic=True,effects=[dict(op='math',path=remaining,operator='sub',value_path=scratch+['gain'],bits=32,signed=True)],to=stem+'.check')])
                nodes[stem+'.check']=dict(transitions=[dict(automatic=True,when=dict(path=remaining,op='lte',value=0),effects=[dict(op='math',path=actor+[level],operator='add',value=1,bits=8,signed=False)],to=stem+'.cap'),dict(automatic=True,to=following_track)])
                nodes[stem+'.cap']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=actor+[level],op='gte',value=100),dict(path=own+['standard_progression'],value=True)]},effects=[dict(op='math',path=actor+[level],operator='sub',value=1,bits=8,signed=False)],to=stem+'.threshold'),dict(automatic=True,to=stem+'.threshold')])
                nodes[stem+'.threshold']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=scratch+['threshold'],value_path=own+['thresholds'],index_path=actor+[level]),dict(op='math',path=remaining,operator='add',value_path=scratch+['threshold'],bits=32,signed=True)],to=stem+'.'+stats[0])])
                for index,stat in enumerate(stats):
                    name=stem+'.'+stat;next_stat=stem+'.'+stats[index+1] if index+1<len(stats) else stem+'.check'
                    choices=[]
                    for band,base in (('below',99 if stat=='max_ep' else 100),('above',201 if stat=='max_hp' else 200)):
                        effects=[dict(op='copy',path=scratch+['target'],value_path=scratch+['profile',stat+'_'+band]),dict(op='set',path=scratch+['denominator'],value=base),dict(op='math',path=scratch+['denominator'],operator='sub',value_path=actor+[level],bits=32,signed=True),dict(op='random',path=scratch+['roll'],maximum=32767,seed_path=['random_seed']),dict(op='copy',path=scratch+['quotient'],value_path=scratch+['roll']),dict(op='math',path=scratch+['quotient'],operator='div',value=100,bits=32,signed=False),dict(op='math',path=scratch+['quotient'],operator='mul',value=100,bits=32,signed=False),dict(op='math',path=scratch+['roll'],operator='sub',value_path=scratch+['quotient'],bits=32,signed=False),dict(op='copy',path=scratch+['score'],value_path=scratch+['target'])]
                        if stat=='max_hp' and band=='below':effects += [dict(op='add',path=scratch+['score'],value=99),dict(op='math',path=scratch+['score'],operator='sub',value_path=actor+[level],bits=32,signed=True)]
                        effects += [dict(op='math',path=scratch+['score'],operator='sub',value_path=actor+[stat],bits=32,signed=True)]
                        if stat=='max_hp':
                            effects += [dict(op='math',path=scratch+['denominator'],operator='mul',value=100,bits=32,signed=True)]
                            if band=='below':effects += [dict(op='math',path=scratch+['score'],operator='mul',value_path=scratch+['roll'],bits=32,signed=True),dict(op='math',path=scratch+['score'],operator='div',value_path=scratch+['denominator'],bits=32,signed=True)]
                            else:effects += [dict(op='math',path=scratch+['score'],operator='div',value_path=scratch+['denominator'],bits=32,signed=True),dict(op='math',path=scratch+['score'],operator='mul',value_path=scratch+['roll'],bits=32,signed=True),dict(op='math',path=scratch+['score'],operator='mul',value=2,bits=32,signed=True)]
                            effects += [dict(op='math',path=scratch+['score'],operator='add',value=2,bits=16,signed=True)]
                            to=name+'.hp_apply'
                        else:
                            effects += [dict(op='math',path=scratch+['score'],operator='mul',value=100,bits=32,signed=True)]
                            to=name+'.divide'
                        choices.append(dict(automatic=True,**(dict(when=dict(path=actor+[level],op='lt',value=100)) if band=='below' else {}),effects=effects,to=to))
                    nodes[name]=dict(transitions=choices)
                    if stat=='max_hp':
                        nodes[name+'.hp_apply']=dict(transitions=[dict(automatic=True,when=dict(path=scratch+['score'],op='gte',value=0),effects=[dict(op='math',path=actor+[stat],operator='add',value_path=scratch+['score'],bits=16,signed=False)],to=name+'.limit'),dict(automatic=True,to=name+'.limit')])
                    else:
                        nodes[name+'.divide']=dict(transitions=[dict(automatic=True,when=dict(path=scratch+['denominator'],value=0),to=name+'.zero'),dict(automatic=True,effects=[dict(op='math',path=scratch+['score'],operator='div',value_path=scratch+['denominator'],bits=32,signed=True)],to=name+'.score')])
                        # MIPS signed division by zero returns +1 for a negative
                        # numerator and -1 otherwise; level99 MP can take this path.
                        nodes[name+'.zero']=dict(transitions=[dict(automatic=True,when=dict(path=scratch+['score'],op='lt',value=0),effects=[dict(op='set',path=scratch+['score'],value=1)],to=name+'.score'),dict(automatic=True,effects=[dict(op='set',path=scratch+['score'],value=-1)],to=name+'.score')])
                        nodes[name+'.score']=dict(transitions=[dict(automatic=True,effects=[dict(op='math',path=scratch+['score'],operator='sub',value=50,bits=32,signed=True),dict(op='math',path=scratch+['score'],operator='add',value_path=scratch+['roll'],bits=16,signed=True)],to=name+'.increment')])
                        nodes[name+'.increment']=dict(transitions=[dict(automatic=True,when=dict(path=scratch+['score'],op='gte',value=50),effects=[dict(op='math',path=actor+[stat],operator='add',value=1,bits=8,signed=False)],to=name+'.limit'),dict(automatic=True,to=name+'.limit')])
                    cap=999 if stat=='max_hp' else 99 if stat=='max_ep' else 200
                    nodes[name+'.limit']=dict(transitions=[dict(automatic=True,when=dict(path=actor+[stat],op='gt',value=cap),effects=[dict(op='set',path=actor+[stat],value=cap)],to=next_stat),dict(automatic=True,to=next_stat)])
        nodes['ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['levels_applied'],value=True)],end='complete')])
        state=dict(apply_levels_requested=False,levels_applied=False,growth_profiles=profiles,thresholds=thresholds,growth_work=dict(profile={},gain=0,threshold=0,target=0,denominator=0,roll=0,quotient=0,score=0))
        return dict(catalog=[dict(id='battle.result_levels',auto_start=True,entry='character.0',when=dict(path=own+['apply_levels_requested'],value=True),nodes=nodes)],initial_world=dict(battle=dict(results=state)),actions={'battle.apply_result_levels':dict(when={'all':[dict(path=own+['ready'],value=True),dict(path=own+['apply_levels_requested'],value=False)]},effects=[dict(op='set',path=own+['apply_levels_requested'],value=True)])},source=dict(growth_table_sha256=hashlib.sha256(resource).hexdigest()))

    @staticmethod
    def result_drops(party_slots=range(3), enemy_slots=range(3,11)):
        """Prepare the eight original ordered drop rolls (Result 801e42c4).

        Keep raw inventory class and item IDs intact until the Result inventory
        commit. Trader Card still consumes the first RNG draw for each enemy.
        """
        own=['battle','results'];nodes={};enemies=tuple(enemy_slots)
        trader={'any':[dict(path=['battle_slots',str(slot),'status32'],op='mask',value=0x800) for slot in party_slots]}
        nodes['card']=dict(transitions=[dict(automatic=True,when=trader,effects=[dict(op='set',path=own+['trader_card'],value=True)],to=f'enemy.{enemies[0]}'),dict(automatic=True,to=f'enemy.{enemies[0]}')])
        for index,slot in enumerate(enemies):
            actor=['battle_slots',str(slot)];raw=own+['drops',str(slot-3)];name=f'enemy.{slot}';following=f'enemy.{enemies[index+1]}' if index+1<len(enemies) else 'ready'
            nodes[name]=dict(transitions=[dict(automatic=True,when=dict(path=own+['enemy_mask'],op='mask',value=1<<(slot-3)),to=name+'.primary'),dict(automatic=True,to=following)])
            for priority in ('primary','secondary'):
                roll=[dict(op='random',path=own+['drop_roll'],maximum=32767,seed_path=['random_seed']),dict(op='copy',path=own+['drop_quotient'],value_path=own+['drop_roll']),dict(op='math',path=own+['drop_quotient'],operator='div',value=100,bits=32,signed=False),dict(op='math',path=own+['drop_quotient'],operator='mul',value=100,bits=32,signed=False),dict(op='math',path=own+['drop_roll'],operator='sub',value_path=own+['drop_quotient'],bits=32,signed=False)]
                nodes[name+'.'+priority]=dict(transitions=[dict(automatic=True,effects=roll,to=name+'.'+priority+'.test')])
                chance=dict(path=own+['drop_roll'],op='lt',value_path=actor+[priority+'_drop_chance'])
                if priority=='primary':chance={'any':[chance,dict(path=own+['trader_card'],value=True)]}
                award=[dict(op='copy',path=raw+['class'],value_path=actor+[priority+'_drop_class']),dict(op='copy',path=raw+['item'],value_path=actor+[priority+'_drop_item'])]
                nodes[name+'.'+priority+'.test']=dict(transitions=[dict(automatic=True,when=chance,effects=award,to=following),dict(automatic=True,to=name+'.secondary' if priority=='primary' else following)])
        nodes['ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['drops_ready'],value=True)],end='complete')])
        state=dict(drops_requested=False,drops_ready=False,trader_card=False,drop_roll=0,drop_quotient=0,drops={str(lane):dict(item=0,**{'class':0}) for lane in range(8)})
        return dict(catalog=[dict(id='battle.result_drops',auto_start=True,entry='card',when=dict(path=own+['drops_requested'],value=True),nodes=nodes)],initial_world=dict(battle=dict(results=state)),actions={'battle.prepare_result_drops':dict(when={'all':[dict(path=own+['levels_applied'],value=True),dict(path=own+['drops_requested'],value=False),dict(path=own+['survivors'],op='gt',value=0)]},effects=[dict(op='set',path=own+['drops_requested'],value=True)])})

    @staticmethod
    def result_ap_levels(resource):
        """Apply at most one AP-per-turn increase per Result (US 801e403c)."""
        own=['battle','results'];nodes={}
        for character in range(11):
            actor=['actors',str(character)];following=f'character.{character+1}' if character<10 else 'ready';choices=[]
            for current,threshold in ((3,resource[character*0x110+0xcc]),(4,resource[character*0x110+0xcd]),(5,resource[character*0x110+0xce]),(6,50)):
                guard={'all':[dict(path=actor+['ap_per_turn'],value=current),dict(path=actor+['level'],op='gte',value=threshold)]}
                if current==6:guard['all'].append(dict(path=own+['advanced_deathblows'],value=True))
                choices.append(dict(automatic=True,when=guard,effects=[dict(op='set',path=actor+['ap_per_turn'],value=current+1)],to=following))
            choices.append(dict(automatic=True,to=following));nodes[f'character.{character}']=dict(transitions=choices)
        nodes['ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['ap_levels_applied'],value=True)],end='complete')])
        state=dict(advanced_deathblows=False,apply_ap_requested=False,ap_levels_applied=False)
        return dict(catalog=[dict(id='battle.result_ap_levels',auto_start=True,entry='character.0',when=dict(path=own+['apply_ap_requested'],value=True),nodes=nodes)],initial_world=dict(battle=dict(results=state)),actions={'battle.apply_result_ap_levels':dict(when={'all':[dict(path=own+['levels_applied'],value=True),dict(path=own+['apply_ap_requested'],value=False)]},effects=[dict(op='set',path=own+['apply_ap_requested'],value=True)])})

    @staticmethod
    def result_unlocks(resource, character_library=(0,2), party_slots=range(3)):
        """Restore the verified Fei/Citan Result unlock paths (801e3a18).

        Requirements and derived mappings come from each original growth record.
        The secondary routine tests Physical Level +62, not Ether Level +63.
        """
        import struct
        own=['battle','results'];nodes={};party_slots=tuple(party_slots)
        for slot_index,slot in enumerate(party_slots):
            actor=['battle_slots',str(slot)];following=f'slot.{party_slots[slot_index+1]}' if slot_index+1<len(party_slots) else 'ready'
            choices=[]
            for character in character_library:
                if character not in (0,2):raise ValueError('This Result linker verifies Fei and Citan unlocks.')
                prefix=f'slot.{slot}.character.{character}';base=character*0x110
                choices.append(dict(automatic=True,when={'all':[dict(path=actor+['filled'],value=True),{'not':dict(path=actor+['status7c'],op='mask',value=0x8000)},dict(path=actor+['character'],value=character)]},to=prefix+'.primary.0'))
                for candidate in range(13):
                    name=prefix+f'.primary.{candidate}';next_candidate=prefix+f'.primary.{candidate+1}' if candidate<12 else prefix+'.secondary.0';mask=0x8000>>candidate
                    exits=[]
                    if candidate==7:exits.append(dict(automatic=True,when=dict(path=own+['advanced_deathblows'],value=False),to=prefix+'.secondary.0'))
                    exits += [dict(automatic=True,when=dict(path=actor+['abilities_0'],op='mask',value=mask),to=next_candidate),dict(automatic=True,when=dict(path=actor+['level'],op='lt',value=resource[base+0x100+candidate]),to=prefix+'.secondary.0')]
                    requirements=[dict(path=actor+[f'proficiency_{i}'],op='gte',value=struct.unpack_from('<H',resource,base+candidate*14+i*2)[0]) for i in range(7)]
                    exits += [dict(automatic=True,when={'all':requirements},effects=[dict(op='math',path=actor+['abilities_0'],operator='bit_or',value=mask,bits=16,signed=False),dict(op='set',path=own+['unlocks',str(slot),'physical'],value=candidate)],to=prefix+'.secondary.0'),dict(automatic=True,to=next_candidate)]
                    nodes[name]=dict(transitions=exits)
                for candidate in range(12):
                    name=prefix+f'.secondary.{candidate}';next_candidate=prefix+f'.secondary.{candidate+1}' if candidate<11 else prefix+'.derived.physical.0';requirement=resource[base+0xf0+candidate];mask=0x8000>>candidate
                    if requirement==255:nodes[name]=dict(transitions=[dict(automatic=True,to=prefix+'.derived.physical.0')]);continue
                    nodes[name]=dict(transitions=[dict(automatic=True,when={'all':[dict(path=actor+['level'],op='gte',value=requirement),{'not':dict(path=actor+['abilities_1'],op='mask',value=mask)}]},effects=[dict(op='math',path=actor+['abilities_1'],operator='bit_or',value=mask,bits=16,signed=False),dict(op='set',path=own+['unlocks',str(slot),'ether'],value=candidate+1)],to=prefix+'.derived.physical.0'),dict(automatic=True,to=next_candidate)])
                for category,count,offset,source_word,destination_word,shift,sentinel in (('physical',9,0xd0,0,2,3,255),('ether',13,0xe0,1,3,0,0)):
                    for index in range(count):
                        name=prefix+f'.derived.{category}.{index}';following_group=prefix+'.derived.ether.0' if category=='physical' else following
                        next_index=prefix+f'.derived.{category}.{index+1}' if index+1<count else following_group;mapping=resource[base+offset+index]
                        if mapping==sentinel:nodes[name]=dict(transitions=[dict(automatic=True,to=following_group)]);continue
                        nodes[name]=dict(transitions=[dict(automatic=True,when=dict(path=actor+[f'abilities_{source_word}'],op='mask',value=0x8000>>((mapping-1)&31)),effects=[dict(op='math',path=actor+[f'abilities_{destination_word}'],operator='bit_or',value=0x8000>>(index+shift),bits=16,signed=False)],to=next_index),dict(automatic=True,to=next_index)])
            choices.append(dict(automatic=True,to=following));nodes[f'slot.{slot}']=dict(transitions=choices)
        nodes['ready']=dict(transitions=[dict(automatic=True,to=f'high.{party_slots[0]}.50')])
        for index,slot in enumerate(party_slots):
            for threshold,mask in ((50,8),(60,4),(70,2)):
                following=f'high.{slot}.{threshold+10}' if threshold<70 else f'high.{party_slots[index+1]}.50' if index+1<len(party_slots) else 'complete'
                actor=['battle_slots',str(slot)]
                nodes[f'high.{slot}.{threshold}']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['level'],op='gte',value=threshold)]},effects=[dict(op='math',path=actor+['abilities_2'],operator='bit_or',value=mask,bits=16,signed=False)],to=following),dict(automatic=True,to=following)])
        nodes['complete']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['unlocks_applied'],value=True)],end='complete')])
        state=dict(apply_unlocks_requested=False,unlocks_applied=False,unlocks={str(slot):dict(physical=0,ether=0) for slot in party_slots})
        return dict(catalog=[dict(id='battle.result_unlocks',auto_start=True,entry=f'slot.{party_slots[0]}',when=dict(path=own+['apply_unlocks_requested'],value=True),nodes=nodes)],initial_world=dict(battle=dict(results=state)),actions={'battle.apply_result_unlocks':dict(when={'all':[dict(path=own+['levels_applied'],value=True),dict(path=own+['apply_unlocks_requested'],value=False)]},effects=[dict(op='set',path=own+['apply_unlocks_requested'],value=True)])})

    @staticmethod
    def result_finalize(party_slots=range(3),conditions=()):
        """Finish on-foot resource persistence, retail Result 801e2888.

        Entity resources/proficiency are already shared. Apply the retail caps
        and one-HP correction, then retire conditions which the original never
        copied back to its persistent character record.
        """
        own=['battle','results'];nodes={};slots=tuple(party_slots)
        for index,slot in enumerate(slots):
            actor=['battle_slots',str(slot)];prefix=f'slot.{slot}';following=f'slot.{slots[index+1]}' if index+1<len(slots) else 'done'
            nodes[prefix]=dict(transitions=[dict(automatic=True,when=dict(path=actor+['filled'],value=True),to=prefix+'.hp'),dict(automatic=True,to=following)])
            for resource,next_node in (('hp','ep'),('ep','fallen')):
                nodes[prefix+'.'+resource]=dict(transitions=[dict(automatic=True,when=dict(path=actor+[resource],op='gt',value_path=actor+['max_'+resource]),effects=[dict(op='copy',path=actor+[resource],value_path=actor+['max_'+resource])],to=prefix+'.'+next_node),dict(automatic=True,to=prefix+'.'+next_node)])
            nodes[prefix+'.fallen']=dict(transitions=[dict(automatic=True,when=dict(path=actor+['status7c'],op='mask',value=0xc000),effects=[dict(op='set',path=actor+['hp'],value=1)],to=prefix+'.conditions'),dict(automatic=True,to=prefix+'.conditions')])
            nodes[prefix+'.conditions']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=actor+[name],value_path=['battle','entry_conditions',str(slot),name]) for name in conditions],to=following)])
        nodes['done']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['finalized'],value=True)],end='complete')])
        return dict(catalog=[dict(id='battle.results.finalize',auto_start=True,when=dict(path=own+['finalize_requested'],value=True),entry=f'slot.{slots[0]}',nodes=nodes)],initial_world=dict(battle=dict(results=dict(finalize_requested=False,finalized=False))),actions={'battle.finalize_results':dict(when={'all':[dict(path=own+['delivered'],value=True),dict(path=own+['finalize_requested'],value=False)]},effects=[dict(op='set',path=own+['finalize_requested'],value=True)])})

    @staticmethod
    def result_delivery():
        """Commit ordered drops to the same category-limited field inventory.

        Result classes differ from Field encoded IDs: consumables use category
        zero, weapons one and accessories two. Quantities and membership have
        one owner across field and battle; full banks discard new stacks.
        """
        from .xenogears_disc import XenogearsDisc
        own=['battle','results'];nodes={}
        eligible={'all':[{'not':dict(path=own+['result_code'],op='mask',value=0xc0)},dict(path=own+['result_code'],op='ne',value=0x21),dict(path=own+['cancelled'],value=False),dict(path=own+['exit_mode'],op='ne',value=3)]}
        gold=[dict(op='copy',path=['gold'],value_path=own+['gold_after']),dict(op='set',path=own+['gold_committed'],value=True)]
        nodes['eligible']=dict(transitions=[dict(automatic=True,when=eligible,to='gold'),dict(automatic=True,to='ready')])
        nodes['gold']=dict(transitions=[dict(automatic=True,when=dict(path=own+['gold_committed'],value=True),to='presentation'),dict(automatic=True,effects=gold,to='presentation')])
        nodes['presentation']=dict(transitions=[dict(automatic=True,when=dict(path=own+['silent_result'],value=True),to='ready'),dict(automatic=True,to='drop.0')])
        for lane in range(8):
            name=f'drop.{lane}';raw=own+['drops',str(lane)];following=f'drop.{lane+1}' if lane<7 else 'ready';choices=[]
            for drop_class,category in enumerate(XenogearsDisc.DROP_CATEGORIES):
                capacity=XenogearsDisc.INVENTORY_BANKS[category][3]
                prefix=name+f'.class.{drop_class}'
                choices.append(dict(automatic=True,when={'all':[dict(path=raw+['item'],op='gt',value=0),dict(path=raw+['class'],value=drop_class)]},effects=[dict(op='copy',path=own+['drop_encoded'],value_path=raw+['item']),dict(op='add',path=own+['drop_encoded'],value=category*256),dict(op='copy',path=own+['row_quantity'],value_path=own+['reward_rows'],index_path=own+['drop_encoded'],default=0)],to=prefix+'.row'))
                nodes[prefix+'.row']=dict(transitions=[dict(automatic=True,effects=[dict(op='array_add',path=own+['reward_order'],value_path=own+['drop_encoded'],unique=True,maximum_count=8),dict(op='add',path=own+['row_quantity'],value=1),dict(op='copy',path=own+['reward_rows'],target_index_path=own+['drop_encoded'],value_path=own+['row_quantity']),dict(op='copy',path=own+['drop_quantity'],value_path=['inventory'],index_path=own+['drop_encoded'],default=0)],to=prefix+'.inventory')])
                write=[dict(op='add',path=own+['drop_quantity'],value=1),dict(op='copy',path=['inventory'],target_index_path=own+['drop_encoded'],value_path=own+['drop_quantity'])]
                cursor=own+['inventory_slot'];free=own+['inventory_free'];identity=own+['inventory_identity'];slots=['inventory_slots',str(category)]
                nodes[prefix+'.inventory']=dict(transitions=[dict(automatic=True,when=dict(path=own+['drop_quantity'],op='gte',value=99),to=following),dict(automatic=True,effects=[dict(op='array_find',path=cursor,value_path=slots,needle_path=own+['drop_encoded']),dict(op='array_find',path=free,value_path=slots,value=-1)],to=prefix+'.match')])
                nodes[prefix+'.match']=dict(transitions=[dict(automatic=True,when=dict(path=cursor,op='gte',value=0),effects=write,to=following),dict(automatic=True,when=dict(path=free,op='gte',value=0),effects=[dict(op='array_set',path=slots,index_path=free,value_path=own+['drop_encoded'])]+write,to=following),dict(automatic=True,to=following)])
            choices.append(dict(automatic=True,to=following));nodes[name]=dict(transitions=choices)
        nodes['ready']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['delivered'],value=True)],end='complete')])
        state=dict(delivery_requested=False,delivered=False,gold_committed=False,silent_result=False,drop_encoded=0,drop_quantity=0,row_quantity=0,reward_rows={},reward_order=[],inventory_slot=0,inventory_free=-1,inventory_identity=-1)
        return dict(catalog=[dict(id='battle.result_delivery',auto_start=True,entry='eligible',when=dict(path=own+['delivery_requested'],value=True),nodes=nodes)],initial_world=dict(battle=dict(results=state)),actions={'battle.commit_result_gold':dict(when={'all':[dict(path=own+['ready'],value=True),dict(path=own+['gold_committed'],value=False),eligible]},effects=gold),'battle.deliver_results':dict(when={'all':[dict(path=own+[flag],value=True) for flag in ('drops_ready','unlocks_applied','ap_levels_applied')]+[dict(path=own+['delivery_requested'],value=False)]},effects=[dict(op='set',path=own+['delivery_requested'],value=True)])})

    @staticmethod
    def turn_cycle(party, enemies, *, end_turn_slots=()):
        """Own normal encounter phases in native flows, independently of input.

        Player playback acknowledges cycle.turn_requested through turn_completed;
        enemy playback acknowledges its sequence boundary. Until completion
        the source timers remain stopped. Victory
        and defeat publish results; rewards and campaign return are separate.
        """
        party=tuple(party);enemies=tuple(enemies);end_turn_slots=tuple(sorted(end_turn_slots))
        if not party or any(slot not in range(3) for slot in party) or not enemies or any(slot not in range(3,11) for slot in enemies) or len(set(party+enemies))!=len(party+enemies) or not set(end_turn_slots)<=set(enemies):raise ValueError('Invalid normal battle turn roster.')
        own=['battle'];cycle=own+['cycle'];nodes={}
        nodes['initialize']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['phase'],value='initializing'),dict(op='set',path=own+['time_enabled'],value=False),dict(op='add',path=own+['initialize_request'],value=1)],to='initialized')])
        nodes['initialized']=dict(transitions=[dict(automatic=True,when=dict(path=own+['initialize_completed'],value_path=own+['initialize_request']),to='party')])
        for name,slots,following,outcome in (('party',party,'enemies','defeat'),('enemies',enemies,'clock','victory')):
            nodes[name]=dict(transitions=[dict(automatic=True,when={'any':[{'all':[dict(path=['battle_slots',str(slot),'filled'],value=True),dict(path=['battle_slots',str(slot),'hp'],op='gt',value=0)]} for slot in slots]},to=following),dict(automatic=True,effects=[dict(op='set',path=own+['phase'],value=outcome),dict(op='set',path=own+['time_enabled'],value=False),dict(op='set',path=cycle+['result'],value=outcome)],end='complete')])
        nodes['clock']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['phase'],value='waiting'),dict(op='set',path=own+['time_enabled'],value=True),dict(op='copy',path=cycle+['time_seen'],value_path=own+['time_completed'])],to='time')])
        nodes['time']=dict(transitions=[dict(automatic=True,when=dict(path=own+['time_completed'],op='gt',value_path=cycle+['time_seen']),effects=[dict(op='set',path=own+['time_enabled'],value=False),dict(op='add',path=own+['select_request'],value=1)],to='selected')])
        nodes['selected']=dict(transitions=[dict(automatic=True,when=dict(path=own+['select_completed'],value_path=own+['select_request']),to='route')])
        nodes['route']=dict(transitions=[dict(automatic=True,when=dict(path=own+['active_slot'],value=slot),to=f'turn.{slot}') for slot in party+enemies]+[dict(automatic=True,to='party')])
        for slot in party+enemies:
            actor=['battle_slots',str(slot)];name=f'turn.{slot}'
            live={'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['hp'],op='gt',value=0)]}
            entry=[dict(op='set',path=own+['phase'],value='player' if slot<3 else 'enemy'),dict(op='set',path=cycle+['turn_slot'],value=slot),dict(op='add',path=cycle+['turn_requested'],value=1),dict(op='math',path=actor+['entity_flags'],operator='bit_and',value=254,bits=8,signed=False)]
            if slot<3:entry += [dict(op='copy',path=own+['remaining_ap'],value_path=actor+['ap_per_turn']),dict(op='set',path=own+['chain'],value=0),dict(op='set',path=own+['player_hit_mask'],value=0),dict(op='set',path=own+['formation_committed'],value=False)]
            else:entry += [dict(op='set',path=['battle_ai','ready_slot'],value=-1),dict(op='set',path=['battle_ai','turn_slot'],value=slot),dict(op='set',path=own+['action_queue','expected_actor'],value=str(slot)),dict(op='set',path=own+['action_queue','expected_program'],value='turn'),dict(op='add',path=own+['action_queue','sequence_requested'],value=1)]
            nodes[name]=dict(transitions=[dict(automatic=True,when=live,effects=[dict(op='set',path=own+['status_expiration','target'],value=slot),dict(op='add',path=own+['status_expiration','requested'],value=1)],to=name+'.status'),dict(automatic=True,effects=[dict(op='set',path=actor+['readiness_ready'],value=-1)],to='party')])
            nodes[name+'.status']=dict(transitions=[dict(automatic=True,when=dict(path=own+['status_expiration','completed'],value_path=own+['status_expiration','requested']),effects=entry,to=name+'.active')])
            if slot>=3:
                nodes[name+'.active']=dict(transitions=[dict(automatic=True,when=dict(path=own+['action_queue','sequence_completed'],value_path=own+['action_queue','sequence_requested']),effects=[dict(op='copy',path=cycle+['turn_completed'],value_path=cycle+['turn_requested'])],to=name+'.finish')])
            else:
                nodes[name+'.active']=dict(transitions=[dict(automatic=True,when=dict(path=cycle+['turn_completed'],value_path=cycle+['turn_requested']),to=name+'.bank')])
                following=name+f'.post.{end_turn_slots[0]}' if end_turn_slots else name+'.finish'
                # Retail 800809b8..80080a24 credits unused AP only when an
                # attack was executed (m2E3). The byte addition precedes the
                # cap at 28; Defend and a cancelled unused selection earn none.
                nodes[name+'.bank']=dict(transitions=[dict(automatic=True,when=dict(path=own+['formation_committed'],value=True),effects=[dict(op='math',path=actor+['ap_stock'],operator='add',value_path=own+['remaining_ap'],bits=8,signed=False)],to=name+'.bank_cap'),dict(automatic=True,to=following)])
                nodes[name+'.bank_cap']=dict(transitions=[dict(automatic=True,when=dict(path=actor+['ap_stock'],op='gt',value=28),effects=[dict(op='set',path=actor+['ap_stock'],value=28)],to=following),dict(automatic=True,to=following)])
                for index,enemy in enumerate(end_turn_slots):
                    post=name+f'.post.{enemy}';following=name+f'.post.{end_turn_slots[index+1]}' if index+1<len(end_turn_slots) else name+'.finish';queue=own+['action_queue'];target=['battle_slots',str(enemy)]
                    eligible={'all':[dict(path=own+['player_hit_mask'],op='mask',value=1<<enemy),dict(path=target+['filled'],value=True),{'any':[dict(path=target+['hp'],op='gt',value=0),dict(path=target+['status34'],op='mask',value=0x800)]}]}
                    request=[dict(op='set',path=own+['phase'],value='player_end'),dict(op='set',path=['battle_ai','ready_slot'],value=-1),dict(op='set',path=['battle_ai','ready_program'],value=''),dict(op='set',path=['battle_ai','end_turn_slot'],value=enemy),dict(op='set',path=queue+['expected_actor'],value=str(enemy)),dict(op='set',path=queue+['expected_program'],value='end_turn'),dict(op='add',path=queue+['sequence_requested'],value=1)]
                    nodes[post]=dict(transitions=[dict(automatic=True,when=eligible,effects=request,to=post+'.wait'),dict(automatic=True,to=following)])
                    nodes[post+'.wait']=dict(transitions=[dict(automatic=True,when=dict(path=queue+['sequence_completed'],value_path=queue+['sequence_requested']),to=following)])
            nodes[name+'.finish']=dict(transitions=[dict(automatic=True,when=live,effects=[dict(op='set',path=own+['reload_completed_slot'],value=-1),dict(op='set',path=own+['reload_slot'],value=slot)],to=name+'.reloaded'),dict(automatic=True,effects=[dict(op='set',path=actor+['readiness_ready'],value=-1)],to='party')])
            nodes[name+'.reloaded']=dict(transitions=[dict(automatic=True,when=dict(path=own+['reload_completed_slot'],value=slot),effects=[dict(op='copy',path=actor+['readiness'],value_path=own+['reload_value']),dict(op='copy',path=actor+['readiness_saved'],value_path=own+['reload_value']),dict(op='set',path=actor+['readiness_ready'],value=0)],to='party')])
        flow=dict(id='battle.turn_cycle',auto_start=True,entry='initialize',when=dict(path=cycle+['enabled'],value=True),end_when=[dict(when=dict(path=own+['phase'],value='escaped'),reason='escape')],nodes=nodes,journal_transitions=False)
        timer=dict(id='battle.turn_clock',auto_start=True,repeatable=True,journal_transitions=False,when={'all':[dict(path=cycle+['enabled'],value=True),dict(path=own+['time_enabled'],value=True),dict(path=['presentation','actor_tick'],op='gt',value_path=cycle+['frame_seen'])]},entry='tick',nodes={'tick':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=cycle+['frame_seen'],value_path=['presentation','actor_tick']),dict(op='add',path=own+['time_request'],value=1)],end='complete')])})
        return dict(catalog=[flow,timer]+[BattleRulesCompiler.on_foot_status_expiration(slot) for slot in party+enemies],initial_world=dict(battle=dict(status_expiration=dict(requested=0,completed=0,target=-1,expired_mask=0),player_hit_mask=0,cycle=dict(enabled=False,turn_slot=-1,turn_requested=0,turn_completed=0,time_seen=0,frame_seen=0,result=''))),actions={'battle.start':dict(when=dict(path=cycle+['enabled'],value=False),effects=[dict(op='set',path=cycle+['enabled'],value=True)])})

    @staticmethod
    def action_sequence(slots,*,player_slots=()):
        """Sequence converted semantic plans across native calculation/playback.

        The calculation leaf acknowledges plan_requested only after preparing
        the whole source queue, including ordered HP/EP application. The audiovisual
        leaf acknowledges each action through completed. The turn owner
        explicitly requests normal or post-player-turn enemy programs.
        """
        slots=tuple(slots)
        if not slots or len(set(slots))!=len(slots) or any(slot not in range(3,11) for slot in slots):raise ValueError('Invalid enemy sequence roster.')
        player_slots=tuple(player_slots)
        if len(set(player_slots))!=len(player_slots) or any(slot not in range(3) for slot in player_slots):raise ValueError('Invalid player sequence roster.')
        own=['battle','action_queue'];cycle=['battle','cycle'];catalog=[]
        for slot in slots+player_slots:
            plan=['battle','player_plan'] if slot<3 else ['battle_ai']
            snapshot=[dict(op='copy',path=own+['actions'],value_path=plan+['actions' if slot<3 else 'plan']),dict(op='copy',path=own+['length'],value_path=plan+['length' if slot<3 else 'plan_length']),dict(op='set',path=own+['index'],value=0),dict(op='add',path=own+['plan_requested'],value=1)]
            nodes={
                'plan':dict(transitions=[dict(automatic=True,effects=snapshot,to='calculated')]),
                'calculated':dict(transitions=[dict(automatic=True,when=dict(path=own+['plan_completed'],value_path=own+['plan_requested']),to='next')]),
                'next':dict(transitions=[dict(automatic=True,when=dict(path=own+['index'],op='gte',value_path=own+['length']),to='program_end'),dict(automatic=True,effects=[dict(op='copy',path=own+['action'],value_path=own+['actions'],index_path=own+['index']),dict(op='add',path=own+['requested'],value=1)],to='played')]),
                'played':dict(transitions=[dict(automatic=True,when=dict(path=own+['completed'],value_path=own+['requested']),effects=[dict(op='add',path=own+['index'],value=1)],to='next')]),
            }
            nodes['program_end']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['sequence_completed'],value_path=own+['running']),dict(op='set',path=own+['name_next'],value=1)],commands=[dict(type='screen.quads.close',args=dict(key=f'battle.attack_name.{index}')) for index in range(1,9)],end='complete')])
            ready=[dict(path=own+['expected_actor'],value=str(slot)),dict(path=own+['sequence_requested'],op='gt',value_path=own+['running'])]
            if slot>=3:ready += [dict(path=['battle_ai','ready_slot'],value=slot),dict(path=['battle_ai','ready_program'],value_path=own+['expected_program'])]
            catalog.append(dict(id=f'battle.{"player_action" if slot<3 else "enemy_turn"}.{slot}',auto_start=True,repeatable=True,journal_transitions=False,entry='plan',when={'all':ready},enter=[dict(op='copy',path=own+['running'],value_path=own+['sequence_requested']),dict(op='set',path=own+['actor'],value=str(slot)),dict(op='copy',path=own+['program'],value_path=own+['expected_program'])],nodes=nodes))
        # Source processBattleAnimation arms the low-byte delay on entry, then
        # returns for N updates. Even a zero delay reaches the next item on the
        # following actor update. Preserve that N+1 boundary and actor pauses.
        catalog.append(dict(id='battle.enemy_delay',auto_start=True,repeatable=True,journal_transitions=False,entry='arm',when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['completed']),dict(path=own+['action','kind'],value='delay')]},nodes={
            'arm':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['deadline'],value_path=['presentation','actor_tick']),dict(op='math',path=own+['deadline'],operator='add',value_path=own+['action','delay'],bits=32,signed=True),dict(op='math',path=own+['deadline'],operator='add',value=1,bits=32,signed=True)],to='wait')]),
            'wait':dict(transitions=[dict(automatic=True,when=dict(path=['presentation','actor_tick'],op='gte',value_path=own+['deadline']),effects=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],end='complete')]),
        }))
        # Name entries are queued playback operations, not AI decisions. The
        # source keeps displayed slots until explicit hide/turn cleanup and
        # advances to the next queued operation on the following actor update.
        for kind in ('show_name','hide_name'):
            nodes={
                'show':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['deadline'],value_path=['presentation','actor_tick']),dict(op='add',path=own+['deadline'],value=1)]+([dict(op='copy',path=own+['name_slot'],value_path=own+['name_next']),dict(op='add',path=own+['name_next'],value=1)] if kind=='show_name' else [dict(op='copy',path=own+['name_slot'],value_path=own+['name_next'],offset=-1)]),to='present')]),
                'present':dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['name_slot'],op='gte',value=1),dict(path=own+['name_slot'],op='lte',value=8)]},commands=[dict(type='battle.attack_name',args=dict(visible=kind=='show_name'),args_from=dict(slot=own+['name_slot'],name=own+['action','name']))],to='wait'),dict(automatic=True,to='wait')]),
                'wait':dict(transitions=[dict(automatic=True,when=dict(path=['presentation','actor_tick'],op='gte',value_path=own+['deadline']),effects=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],end='complete')]),
            }
            nodes['show']['transitions'][0]['when']=dict(path=own+['name_next'],op='lte' if kind=='show_name' else 'gt',value=8 if kind=='show_name' else 1)
            nodes['show']['transitions'].append(dict(automatic=True,effects=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],end='absent'))
            catalog.append(dict(id='battle.queue_'+kind,auto_start=True,repeatable=True,journal_transitions=False,entry='show',when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['completed']),dict(path=own+['action','kind'],value=kind)]},nodes=nodes))
        catalog.append(dict(id='battle.queue_relocate',auto_start=True,repeatable=True,journal_transitions=False,entry='done',when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['completed']),dict(path=own+['action','kind'],value='relocate')]},nodes={'done':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],end='complete')])}))
        return dict(catalog=catalog,initial_world=dict(battle=dict(player_plan=dict(actions={},length=0),action_queue=dict(running=0,sequence_requested=0,sequence_completed=0,expected_actor='',expected_program='',actor='',program='',actions={},length=0,index=0,action={},plan_requested=0,plan_completed=0,requested=0,completed=0,deadline=0,name_next=1,name_slot=0))))

    @staticmethod
    def action_plan_calculation(catalog,slots,party_slots):
        """Inline the existing native rules into ordered source queue preparation.

        Each attack computes all selected targets, applies its aggregate once,
        and snapshots results before the next attack. Inlining preserves atomic
        queue preparation without repeatedly restarting a rule flow in one tick.
        """
        from copy import deepcopy
        definitions={flow['id']:flow for flow in catalog};party_slots=tuple(party_slots);slots=tuple(slots)
        if not party_slots or any(slot not in range(3) for slot in party_slots):raise ValueError('Action queue preparation requires on-foot party slots.')
        own=['battle','action_calculation'];queue=['battle','action_queue'];result=[]
        for actor in slots+party_slots:
            targets=slots if actor in party_slots else party_slots
            records=sorted({int(flow['id'].rsplit('.',1)[1]) for flow in catalog if flow['id'].startswith((f'battle.rules.physical.{actor}.',f'battle.rules.drain.{actor}.'))})
            if not records:continue
            nodes={
                'read':dict(transitions=[dict(automatic=True,when=dict(path=own+['index'],op='gte',value_path=queue+['length']),end='complete'),dict(automatic=True,effects=[dict(op='copy',path=own+['action'],value_path=queue+['actions'],index_path=own+['index'])],to='kind')]),
                'kind':dict(transitions=[dict(automatic=True,when=dict(path=own+['action','kind'],value='attack'),to='begin'),dict(automatic=True,when=dict(path=own+['action','kind'],op='in',value=['approach','relocate']),to='approach'),dict(automatic=True,to='advance')]),
                'advance':dict(transitions=[dict(automatic=True,effects=[dict(op='math',path=own+['index'],operator='add',value=1,bits=32,signed=True)],to='read')]),
            }
            before=[dict(op='set',path=own+['damage'],value={str(slot):dict(type=-1,amount=0) for slot in range(11)}),dict(op='set',path=own+['action','before'],value={str(slot):{} for slot in range(11)}),dict(op='copy',path=own+['unsupported_mask'],value_path=own+['action','target_mask']),dict(op='math',path=own+['unsupported_mask'],operator='bit_and',value=65535^sum(1<<slot for slot in targets),bits=16,signed=False)]
            before += [dict(op='copy',path=own+['action','before',str(slot),field],value_path=['battle_slots',str(slot),field]) for slot in range(11) for field in ('hp','ep','status7c')]
            nodes['begin']=dict(transitions=[dict(automatic=True,effects=before,to='mask')])
            nodes['mask']=dict(transitions=[dict(automatic=True,when=dict(path=own+['unsupported_mask'],op='ne',value=0),to='unsupported.mask'),dict(automatic=True,to=f'target.{targets[0]}')])
            for index,target in enumerate(targets):
                following=f'target.{targets[index+1]}' if index+1<len(targets) else 'flush'
                nodes[f'target.{target}']=dict(transitions=[dict(automatic=True,when=dict(path=own+['action','target_mask'],op='mask',value=1<<target),effects=[dict(op='set',path=['battle','attack_actor'],value=actor),dict(op='set',path=['battle','attack_target'],value=target),dict(op='copy',path=['battle','attack_id'],value_path=own+['action','damage_record']),dict(op='add',path=['battle','attack_request'],value=1)],to=f'record.{target}'),dict(automatic=True,to=following)])
                nodes[f'record.{target}']=dict(transitions=[dict(automatic=True,when=dict(path=own+['action','damage_record'],value=record),to=f'calculate.{target}.{record}.enter') for record in records]+[dict(automatic=True,to='unsupported.record')])
                for record in records:
                    physical=definitions.get(f'battle.rules.physical.{actor}.{target}.{record}',definitions.get(f'battle.rules.drain.{actor}.{target}.{record}'))
                    post=definitions.get(f'battle.rules.post.{actor}.{target}.{record}')
                    if physical is None or post is None:raise ValueError('Missing converted enemy calculation/post-result branch.')
                    for template,prefix,exit_node in ((physical,f'calculate.{target}.{record}.',f'post.{target}.{record}.enter'),(post,f'post.{target}.{record}.',f'merge.{target}.0')):
                        nodes[prefix+'enter']=dict(transitions=[dict(automatic=True,effects=deepcopy(template.get('enter',[])),to=prefix+template['entry'])])
                        for key,node in template['nodes'].items():
                            converted=deepcopy(node)
                            for edge in converted['transitions']:
                                if not edge.get('automatic',False) or edge.get('commands'):raise ValueError('Enemy calculation graph contains a presentation boundary.')
                                if 'end' in edge:
                                    edge.pop('end');edge['to']=exit_node;edge.setdefault('effects',[]).extend(deepcopy(template.get('on_end',[])))
                                else:edge['to']=prefix+edge['to']
                            nodes[prefix+key]=converted
                for recipient in range(11):
                    next_merge=f'merge.{target}.{recipient+1}' if recipient<10 else following
                    nodes[f'merge.{target}.{recipient}']=dict(transitions=[dict(automatic=True,when=dict(path=['battle','damage',str(recipient),'type'],op='ne',value=-1),effects=[dict(op='copy',path=own+['damage',str(recipient)],value_path=['battle','damage',str(recipient)])],to=next_merge),dict(automatic=True,to=next_merge)])
            # Source prepares row changes before playing the queue, but
            # captures the pre-change route/home for the approach itself.
            actor_path=['battle_slots',str(actor)]
            nodes['approach']=dict(transitions=[dict(automatic=True,when=dict(path=own+['action','target_mask'],op='mask',value=1<<target),to=f'approach.{target}') for target in targets]+[dict(automatic=True,when=dict(path=own+['action','target_mask'],value=0),to=f'approach.{targets[0]}'),dict(automatic=True,to='unsupported.mask')])
            for target in targets:
                target_path=['battle_slots',str(target)];prefix=f'approach.{target}'
                enter=[dict(op='set',path=own+['action','target'],value=target),dict(op='copy',path=own+['action','start_home'],value_path=actor_path+['home']),dict(op='copy',path=own+['action','route'],value_path=['battle_layout','routes'],index_path=actor_path+['row']),dict(op='copy',path=own+['action','route'],value_path=own+['action','route'],index_path=target_path+['row'])]
                nodes[prefix]=dict(transitions=[dict(automatic=True,effects=enter,to=prefix+'.row')])
                nodes[prefix+'.row']=dict(transitions=[dict(automatic=True,when={'any':[dict(path=actor_path+['row'],value_path=target_path+['row']),dict(path=own+['action','delay'],value=1)]+([dict(path=own+['action','kind'],value='approach')] if actor<3 else [])},to=prefix+'.store'),dict(automatic=True,effects=[dict(op='copy',path=own+['old_row_index'],value_path=actor_path+['row'],offset=8 if actor>=3 else 0),dict(op='copy',path=own+['new_row_index'],value_path=target_path+['row'],offset=8 if actor>=3 else 0),dict(op='copy',path=own+['old_row'],value_path=['battle_formations'],index_path=own+['old_row_index']),dict(op='copy',path=own+['new_row'],value_path=['battle_formations'],index_path=own+['new_row_index'])],to=prefix+'.capacity')])
                nodes[prefix+'.capacity']=dict(transitions=[dict(automatic=True,when=dict(path=own+['new_row','count'],op='gte',value=4),to=prefix+'.store'),dict(automatic=True,to=prefix+'.member')])
                nodes[prefix+'.member']=dict(transitions=[dict(automatic=True,when={'not':dict(path=own+['new_row','member_mask'],op='mask',value=1<<member)},effects=[dict(op='set',path=own+['new_member'],value=member)],to=prefix+'.move') for member in range(4)]+[dict(automatic=True,to='unsupported.formation')])
                move=[dict(op='set',path=own+['mask'],value=1),dict(op='math',path=own+['mask'],operator='shift_left',value_path=actor_path+['member'],bits=8,signed=False),dict(op='math',path=own+['mask'],operator='bit_xor',value=255,bits=8,signed=False),dict(op='math',path=own+['old_row','member_mask'],operator='bit_and',value_path=own+['mask'],bits=8,signed=False),dict(op='math',path=own+['old_row','count'],operator='sub',value=1,bits=8,signed=False),dict(op='set',path=own+['mask'],value=1),dict(op='math',path=own+['mask'],operator='shift_left',value_path=own+['new_member'],bits=8,signed=False),dict(op='math',path=own+['new_row','member_mask'],operator='bit_or',value_path=own+['mask'],bits=8,signed=False),dict(op='math',path=own+['new_row','count'],operator='add',value=1,bits=8,signed=False),dict(op='copy',path=['battle_formations'],target_index_path=own+['old_row_index'],value_path=own+['old_row']),dict(op='copy',path=['battle_formations'],target_index_path=own+['new_row_index'],value_path=own+['new_row']),dict(op='copy',path=actor_path+['row'],value_path=target_path+['row']),dict(op='copy',path=actor_path+['member'],value_path=own+['new_member']),dict(op='copy',path=own+['position_index'],value_path=own+['new_member'],offset=3 if actor>=3 else 0),dict(op='copy',path=actor_path+['home'],value_path=['battle_layout','positions'],index_path=actor_path+['row']),dict(op='copy',path=actor_path+['home'],value_path=actor_path+['home'],index_path=own+['position_index'])]
                nodes[prefix+'.move']=dict(transitions=[dict(automatic=True,effects=move,to=prefix+'.store')])
                nodes[prefix+'.store']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['action','home'],value_path=actor_path+['home']),dict(op='copy',path=queue+['actions'],target_index_path=own+['index'],value_path=own+['action'])],to='advance')])
            apply=definitions['battle.rules.apply_damage'];prefix='apply.'
            nodes['flush']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=['battle','damage'],value_path=own+['damage'])]+deepcopy(apply.get('enter',[])),to=prefix+apply['entry'])])
            for key,node in apply['nodes'].items():
                converted=deepcopy(node)
                for edge in converted['transitions']:
                    if not edge.get('automatic',False) or edge.get('commands'):raise ValueError('Damage application graph contains a presentation boundary.')
                    if 'end' in edge:
                        edge.pop('end');edge['to']='snapshot';edge.setdefault('effects',[]).extend(deepcopy(apply.get('on_end',[])))
                    else:edge['to']=prefix+edge['to']
                nodes[prefix+key]=converted
            snapshot=[dict(op='copy',path=own+['action','damage'],value_path=['battle','damage']),dict(op='set',path=own+['action','after'],value={str(slot):{} for slot in range(11)})]
            snapshot += [dict(op='copy',path=own+['action','after',str(slot),field],value_path=['battle_slots',str(slot),field]) for slot in range(11) for field in ('hp','ep','status7c')]
            snapshot.append(dict(op='copy',path=queue+['actions'],target_index_path=own+['index'],value_path=own+['action']))
            nodes['snapshot']=dict(transitions=[dict(automatic=True,effects=snapshot,to='training' if actor in party_slots else 'advance')])
            if actor in party_slots:
                actor_path=['battle_slots',str(actor)]
                nodes['training']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['action','damage_record'],value=record),dict(path=actor_path+[f'proficiency_{record}'],op='lt',value=65000)]},effects=[dict(op='math',path=actor_path+[f'proficiency_{record}'],operator='add',value_path=actor_path+[field],bits=16,signed=False) for field in ('learning_rate','learning_modifier')],to='advance') for record in range(7)]+[dict(automatic=True,to='advance')])
            for problem in ('mask','record','formation'):
                nodes['unsupported.'+problem]=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['error'],value=problem)],commands=[dict(type='battle.error',args=dict(message='The imported on-foot action '+problem+' is outside the installed on-foot calculation branches.'))],end='unsupported')])
            result.append(dict(id=f'battle.action_calculation.{actor}',auto_start=True,repeatable=True,journal_transitions=False,entry='read',when={'all':[dict(path=queue+['actor'],value=str(actor)),dict(path=queue+['plan_requested'],op='gt',value_path=queue+['plan_completed'])]},enter=[dict(op='copy',path=own+['running'],value_path=queue+['plan_requested']),dict(op='set',path=own+['index'],value=0),dict(op='set',path=['battle','inline_calculation'],value=True)],on_end=[dict(op='copy',path=queue+['plan_completed'],value_path=own+['running']),dict(op='set',path=['battle','inline_calculation'],value=False)],nodes=nodes))
        return dict(catalog=result,initial_world=dict(battle=dict(inline_calculation=False,action_calculation=dict(running=0,index=0,action={},damage={},unsupported_mask=0,error=''))))

    @staticmethod
    def damage_displays(clock_path=('presentation','actor_tick')):
        """Pending hit glyphs and their retail 60Hz source-clock lifetimes.

        The host maintains source_mirror (coreAC bit2), independently of art
        frame flips. Layout binds to the game's glyph presenter; movement,
        cancellation, color and lifetime remain native event graphs.
        """
        own=['battle','display'];catalog=[]
        display=dict(requested=0,running=0,completed=0,special_seen=False,slots={})
        nodes={}
        for slot in range(11):
            actor=['battle_slots',str(slot)];damage=['battle','damage',str(slot)];popup=own+['slots',str(slot)]
            following=f'{slot+1}.mark' if slot<10 else 'done'
            nodes[f'{slot}.mark']=dict(transitions=[dict(automatic=True,when=dict(path=damage+['type'],value=7),effects=[dict(op='set',path=own+['special_seen'],value=True)],to=f'{slot}.check'),dict(automatic=True,to=f'{slot}.check')])
            eligible={'all':[dict(path=actor+['filled'],value=True),{'not':dict(path=damage+['type'],value=-1)},{'not':dict(path=damage+['amount'],value=65535)},{'not':{'all':[dict(path=['battle','attack_actor'],value=slot),dict(path=own+['special_seen'],value=True)]}}]}
            nodes[f'{slot}.check']=dict(transitions=[dict(automatic=True,when=eligible,effects=[dict(op='copy',path=popup+['type'],value_path=damage+['type']),dict(op='copy',path=popup+['amount'],value_path=damage+['amount']),dict(op='copy',path=popup+['source_mirror'],value_path=actor+['source_mirror']),dict(op='add',path=popup+['requested'],value=1),dict(op='set',path=damage+['amount'],value=65535)],to=following),dict(automatic=True,to=following)])
        nodes['done']=dict(transitions=[dict(automatic=True,end='complete')])
        catalog.append(dict(id='battle.display.dispatch',auto_start=True,repeatable=True,journal_transitions=False,entry='0.mark',when=dict(path=own+['requested'],op='gt',value_path=own+['completed']),enter=[dict(op='copy',path=own+['running'],value_path=own+['requested']),dict(op='set',path=own+['special_seen'],value=False)],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['running'])],nodes=nodes))
        for slot in range(11):
            identifier=f'battle.display.{slot}';popup=own+['slots',str(slot)]
            display['slots'][str(slot)]=dict(requested=0,running=0,completed=0,type=-1,amount=0,source_mirror=False,bytes={'0':128,'1':128,'2':128},color={'0':1,'1':1,'2':1,'3':1},delta=[-.1875,0,0],start_tick=0,deadline=0)
            color_effects=[dict(op='copy',path=popup+['color',str(index)],value_path=popup+['bytes',str(index)],scale=1/128) for index in range(3)]
            style=dict(type='screen.quads.style',args=dict(key=identifier),args_from={name:popup+['color',str(index)] for index,name in enumerate(('red','green','blue','opacity'))})
            nodes={}
            tones=[dict(automatic=True,when=dict(path=popup+['type'],value=kind),effects=[dict(op='set',path=popup+['bytes'],value={str(i):value for i,value in enumerate(rgb)})],to='opacity') for kind,rgb in ((2,(0,128,0)),(3,(128,0,128)),(5,(128,0,0)),(11,(0,0,128)))]
            tones.append(dict(automatic=True,effects=[dict(op='set',path=popup+['bytes'],value={str(i):128 for i in range(3)})],to='opacity'));nodes['tone']=dict(transitions=tones)
            nodes['opacity']=dict(transitions=[dict(automatic=True,when=dict(path=popup+['type'],value=4),effects=[dict(op='set',path=popup+['color','3'],value=.5)],to='direction'),dict(automatic=True,effects=[dict(op='set',path=popup+['color','3'],value=1)],to='direction')])
            nodes['direction']=dict(transitions=[dict(automatic=True,when=dict(path=popup+['source_mirror'],value=True),effects=[dict(op='set',path=popup+['delta'],value=[.1875,0,0])],to='show'),dict(automatic=True,effects=[dict(op='set',path=popup+['delta'],value=[-.1875,0,0])],to='show')])
            nodes['show']=dict(transitions=[dict(automatic=True,effects=color_effects,commands=[dict(type='battle.damage_display',args=dict(actor=str(slot),key=identifier),args_from=dict(amount=popup+['amount'],type=popup+['type'],**{name:popup+['color',str(index)] for index,name in enumerate(('red','green','blue','opacity'))}),**{'await':True})],to='shown')])
            nodes['shown']=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),effects=[dict(op='copy',path=popup+['start_tick'],scope='facts',value_path=['actor_tick'])],to='route')])
            nodes['route']=dict(transitions=[dict(automatic=True,when=dict(path=popup+['type'],value=4),to='miss.1.arm'),dict(automatic=True,to='motion.1.arm')])
            for frame in range(1,10):
                prefix=f'motion.{frame}';following=f'motion.{frame+1}.arm' if frame<9 else 'hold.arm'
                nodes[prefix+'.arm']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=popup+['deadline'],value_path=popup+['start_tick'],offset=frame)],to=prefix+'.wait')])
                nodes[prefix+'.wait']=dict(transitions=[dict(automatic=True,when=dict(path=list(clock_path),op='gte',value_path=popup+['deadline']),commands=[dict(type='screen.quads.move',args=dict(key=identifier),args_from=dict(delta=popup+['delta']))],to=following)])
            nodes['hold.arm']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=popup+['deadline'],value_path=popup+['start_tick'],offset=26)],to='hold.wait')])
            nodes['hold.wait']=dict(transitions=[dict(automatic=True,when=dict(path=list(clock_path),op='gte',value_path=popup+['deadline']),effects=[dict(op='set',path=popup+['color','3'],value=.5)],commands=[style],to='fade.1.arm')])
            for frame in range(1,17):
                prefix=f'fade.{frame}';following=f'fade.{frame+1}.arm' if frame<16 else None
                nodes[prefix+'.arm']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=popup+['deadline'],value_path=popup+['start_tick'],offset=26+frame)],to=prefix+'.wait')])
                nodes[prefix+'.wait']=dict(transitions=[dict(automatic=True,when=dict(path=list(clock_path),op='gte',value_path=popup+['deadline']),to=prefix+'.red')])
                nodes[prefix+'.red']=dict(transitions=[dict(automatic=True,when=dict(path=popup+['bytes','0'],op='lt',value=8),effects=[dict(op='set',path=popup+['bytes','0'],value=0)],to=prefix+'.green'),dict(automatic=True,effects=[dict(op='math',path=popup+['bytes','0'],operator='sub',value=8,bits=8,signed=False)],to=prefix+'.green')])
                nodes[prefix+'.green']=dict(transitions=[dict(automatic=True,when=dict(path=popup+['bytes','0'],op='lt',value=8),effects=[dict(op='set',path=popup+['bytes','1'],value=0),dict(op='set',path=popup+['bytes','2'],value=0)],to=prefix+'.publish'),dict(automatic=True,effects=[dict(op='copy',path=popup+['bytes','1'],value_path=popup+['bytes','0'],offset=-8),dict(op='copy',path=popup+['bytes','2'],value_path=popup+['bytes','0'],offset=-8)],to=prefix+'.publish')])
                nodes[prefix+'.publish']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=popup+['bytes',str(i)],value=0) for i in range(3)]},effects=color_effects,commands=[style],end='complete'),dict(automatic=True,effects=color_effects,commands=[style],**(dict(to=following) if following else dict(end='complete')))])
            for frame in range(1,66):
                prefix=f'miss.{frame}';following=f'miss.{frame+1}.arm'
                nodes[prefix+'.arm']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=popup+['deadline'],value_path=popup+['start_tick'],offset=frame)],to=prefix+'.wait')])
                changes=[dict(op='math',path=popup+['bytes',str(i)],operator='sub',value=2,bits=8,signed=False) for i in range(3)]+color_effects
                nodes[prefix+'.wait']=dict(transitions=[dict(automatic=True,when=dict(path=list(clock_path),op='gte',value_path=popup+['deadline']),effects=changes,commands=[style] if frame<65 else [],**(dict(to=following) if frame<65 else dict(end='complete')))])
            catalog.append(dict(id=identifier,auto_start=True,repeatable=True,journal_transitions=False,entry='tone',when=dict(path=popup+['requested'],op='gt',value_path=popup+['completed']),sustain=dict(path=popup+['requested'],value_path=popup+['running']),enter=[dict(op='copy',path=popup+['running'],value_path=popup+['requested'])],on_end=[dict(op='copy',path=popup+['completed'],value_path=popup+['running'])],end_commands=[dict(type='screen.quads.close',args=dict(key=identifier))],nodes=nodes))
        return dict(catalog=catalog,initial_world=dict(battle=dict(display=display),presentation=dict(actor_tick=0)))

    @staticmethod
    def turn_selection():
        """Select the first ready entry in circular order (retail 80072458).

        The lowest-countdown helper is used for presentation facing, not this
        gameplay decision. Unavailable entries are skipped without moving the
        persistent cursor when no actor is ready.
        """
        own=['battle'];scan=own+['selection'];nodes={}
        def edge(to=None,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects),**({'to':to} if to else {'end':'complete'}))
            if when is not None:result['when']=when
            return result
        def set_(path,value):return dict(op='set',path=path,value=value)
        def copy(path,value_path,**options):return dict(op='copy',path=path,value_path=value_path,**options)
        def math(path,operator,value):return dict(op='math',path=path,operator=operator,value=value,bits=32,signed=True)
        nodes['start']=dict(transitions=[edge('read',effects=[set_(own+['active_slot'],-1),set_(scan,dict(count=0)),copy(scan+['cursor'],own+['turn_cursor'])])])
        nodes['read']=dict(transitions=[edge('check',effects=[copy(scan+['candidate'],own+['turn_order'],index_path=scan+['cursor'])])])
        choices=[]
        for slot in range(11):
            choices.append(edge('selected',{'all':[dict(path=scan+['candidate'],value=slot),dict(path=['battle_slots',str(slot),'readiness_ready'],value=1)]},[set_(own+['active_slot'],slot),copy(own+['turn_cursor'],scan+['cursor']),math(own+['turn_cursor'],'add',1)]))
        choices.append(edge('advance',effects=[math(scan+['count'],'add',1),math(scan+['cursor'],'add',1)]));nodes['check']=dict(transitions=choices)
        nodes['selected']=dict(transitions=[edge(when=dict(path=own+['turn_cursor'],value=11),effects=[set_(own+['turn_cursor'],0)]),edge()])
        nodes['advance']=dict(transitions=[edge(when=dict(path=scan+['count'],value=11)),edge('read',dict(path=scan+['cursor'],value=11),[set_(scan+['cursor'],0)]),edge('read')])
        flow=dict(id='battle.turn_selection',auto_start=True,repeatable=True,when=dict(path=own+['select_request'],op='gt',value_path=own+['select_completed']),entry='start',nodes=nodes,on_end=[copy(own+['select_completed'],own+['select_request'])],journal_transitions=False)
        return dict(catalog=[flow],initial_world=dict(battle=dict(select_request=0,select_completed=0,active_slot=-1,selection={})))

    @staticmethod
    def readiness_initialize():
        """Startup timers, rejected-duplicate turn order and earliest-turn offset.

        Retail loader 801e4e7c calls readiness_reload for each occupied slot.
        Its shared random-range routine uses low-byte modulo11, not scaling.
        """
        own=['battle'];scratch=own+['initiative'];nodes={}
        def edge(to=None,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects),**({'to':to} if to else {'end':'complete'}))
            if when is not None:result['when']=when
            return result
        def set_(path,value):return dict(op='set',path=path,value=value)
        def copy(path,value_path):return dict(op='copy',path=path,value_path=value_path)
        def math(path,operator,value=None,value_path=None,bits=32,signed=True):return dict(op='math',path=path,operator=operator,bits=bits,signed=signed,**(dict(value_path=value_path) if value_path else dict(value=value)))
        nodes['start']=dict(transitions=[edge('timer.0',effects=[set_(own+['time_enabled'],False),set_(own+['turn_order'],[]),set_(own+['turn_cursor'],0),set_(scratch,dict(used=0,count=0,roll=0,quotient=0,minimum=65535,offset=0))])])
        for slot in range(11):
            actor=['battle_slots',str(slot)];prefix=f'timer.{slot}';following=f'timer.{slot+1}' if slot<10 else 'order.draw'
            reset=[set_(actor+['readiness_ready'],0),set_(actor+['readiness_half'],0)]
            nodes[prefix]=dict(transitions=[edge(prefix+'.wait',dict(path=actor+['filled'],value=True),reset+[set_(own+['reload_completed_slot'],-1),set_(own+['reload_slot'],slot)]),edge(following,effects=reset+[set_(actor+['readiness'],255),set_(actor+['readiness_saved'],255)])])
            nodes[prefix+'.wait']=dict(transitions=[edge(following,dict(path=own+['reload_completed_slot'],value=slot),[copy(actor+['readiness'],own+['reload_value']),copy(actor+['readiness_saved'],own+['reload_value'])])])
        roll=scratch+['roll'];quotient=scratch+['quotient'];used=scratch+['used']
        nodes['order.draw']=dict(transitions=[edge('order.check',effects=[dict(op='random',path=roll,maximum=32767,seed_path=['random_seed']),math(roll,'bit_and',255),copy(quotient,roll),math(quotient,'div',11),math(quotient,'mul',11),math(roll,'sub',value_path=quotient),set_(scratch+['bit'],1),math(scratch+['bit'],'shift_left',value_path=roll)])])
        nodes['order.check']=dict(transitions=[edge('order.draw',dict(path=used,op='mask',value_path=scratch+['bit'])),edge('order.count',effects=[math(used,'bit_or',value_path=scratch+['bit']),dict(op='array_add',path=own+['turn_order'],value_path=roll,maximum_count=11),math(scratch+['count'],'add',1)])])
        nodes['order.count']=dict(transitions=[edge('flag.3',dict(path=scratch+['count'],value=11)),edge('order.draw')])
        for slot in range(3,11):
            actor=['battle_slots',str(slot)];following=f'flag.{slot+1}' if slot<10 else 'minimum.0'
            nodes[f'flag.{slot}']=dict(transitions=[edge(following,{'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['status34'],op='mask',value=0x200)]},[set_(actor+['readiness'],1),set_(actor+['readiness_saved'],1)]),edge(following)])
        for slot in range(11):
            actor=['battle_slots',str(slot)];following=f'minimum.{slot+1}' if slot<10 else 'offset'
            nodes[f'minimum.{slot}']=dict(transitions=[edge(following,{'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['readiness'],op='lt',value_path=scratch+['minimum'])]},[copy(scratch+['minimum'],actor+['readiness'])]),edge(following)])
        nodes['offset']=dict(transitions=[edge('normalize.0',effects=[copy(scratch+['offset'],scratch+['minimum']),math(scratch+['offset'],'sub',1)])])
        for slot in range(11):
            actor=['battle_slots',str(slot)];following=f'normalize.{slot+1}' if slot<10 else None
            nodes[f'normalize.{slot}']=dict(transitions=[edge(following,dict(path=actor+['filled'],value=True),[math(actor+['readiness'],'sub',value_path=scratch+['offset'],bits=16,signed=False)]),edge(following)])
        flow=dict(id='battle.readiness_initialize',auto_start=True,repeatable=True,when=dict(path=own+['initialize_request'],op='gt',value_path=own+['initialize_completed']),entry='start',nodes=nodes,on_end=[copy(own+['initialize_completed'],own+['initialize_request'])],journal_transitions=False)
        return dict(catalog=[flow],initial_world=dict(battle=dict(initialize_request=0,initialize_completed=0,turn_order=[],turn_cursor=0,initiative={})))

    @staticmethod
    def readiness_reload():
        """Translate the source delay calculation (retail US 80098af8)."""
        own=['battle'];scratch=own+['reload'];catalog=[]
        for slot in range(11):
            actor=['battle_slots',str(slot)];nodes={}
            def edge(to=None,when=None,effects=()):
                result=dict(automatic=True,effects=list(effects),**({'to':to} if to else {'end':'complete'}))
                if when is not None:result['when']=when
                return result
            def set_(path,value):return dict(op='set',path=path,value=value)
            def copy(path,value_path):return dict(op='copy',path=path,value_path=value_path)
            def math(path,operator,value=None,value_path=None,bits=32,signed=True):return dict(op='math',path=path,operator=operator,bits=bits,signed=signed,**(dict(value_path=value_path) if value_path else dict(value=value)))
            score=scratch+['score'];roll=scratch+['roll'];result=own+['reload_value']
            if slot<3:
                nodes['start']=dict(transitions=[edge('delta',dict(path=actor+['mounted'],value=True),[copy(score,actor+['gear_agility'])]),edge('delta',effects=[copy(score,actor+['agility'])])])
                nodes['delta']=dict(transitions=[edge('delta.check',effects=[math(score,'sub',value_path=actor+['action_modifier'])])])
                nodes['delta.check']=dict(transitions=[edge('normalize',dict(path=score,op='lte',value=0),[set_(score,9)]),edge('normalize',effects=[math(score,'mul',9)])])
            else:nodes['start']=dict(transitions=[edge('normalize',effects=[copy(score,actor+['agility']),math(score,'mul',9)])])
            nodes['normalize']=dict(transitions=[edge('draw',dict(path=score,op='gt',value=165),[set_(score,160)]),edge('draw')])
            nodes['draw']=dict(transitions=[edge(effects=[dict(op='random',path=roll,maximum=32767,seed_path=['random_seed']),math(roll,'bit_and',7),math(roll,'sub',4),set_(result,165),math(result,'sub',value_path=score),math(result,'sub',value_path=roll,bits=8,signed=False)])])
            catalog.append(dict(id=f'battle.readiness_reload.{slot}',auto_start=True,repeatable=True,when=dict(path=own+['reload_slot'],value=slot),entry='start',nodes=nodes,on_end=[set_(own+['reload_slot'],-1),set_(own+['reload_completed_slot'],slot)],journal_transitions=False))
        return dict(catalog=catalog,initial_world=dict(battle=dict(reload_slot=-1,reload_completed_slot=-1,reload_value=0,reload={})))

    @staticmethod
    def readiness():
        """One original BattleTimeProgress update (retail US 8007171c).

        The host requests source ticks independently of display cadence. Stop
        duration wraps as an unsigned byte; readiness tests the signed low word.
        Slots and their readiness fields are supplied by battle initialization.
        """
        own=['battle'];nodes={};step=own+['time_step']
        def edge(to,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects),**({'to':to} if to else {'end':'complete'}))
            if when is not None:result['when']=when
            return result
        def set_(path,value):return dict(op='set',path=path,value=value)
        def math(path,operator,value=None,value_path=None,bits=16,signed=False):return dict(op='math',path=path,operator=operator,bits=bits,signed=signed,**(dict(value_path=value_path) if value_path else dict(value=value)))
        nodes['start']=dict(transitions=[edge('slot.0',dict(path=own+['time_enabled'],value=True)),edge(None)])
        for slot in range(11):
            prefix=f'slot.{slot}';following=f'slot.{slot+1}' if slot<10 else None;actor=['battle_slots',str(slot)]
            nodes[prefix]=dict(transitions=[edge(prefix+'.speed',{'all':[dict(path=actor+['filled'],value=True),dict(path=actor+['readiness_ready'],value=0)]},[set_(step,1)]),edge(following)])
            nodes[prefix+'.speed']=dict(transitions=[edge(prefix+'.slow',{'any':[dict(path=actor+[status],op='mask',value=0x8000) for status in ('status84','status86')]},[set_(step,2)]),edge(prefix+'.slow')])
            nodes[prefix+'.slow']=dict(transitions=[edge(prefix+'.slow.check',dict(path=actor+['status7c'],op='mask',value=0x1000),[math(actor+['readiness_half'],'bit_xor',1)]),edge(prefix+'.stop')])
            nodes[prefix+'.slow.check']=dict(transitions=[edge(following,dict(path=actor+['readiness_half'],op='ne',value=0)),edge(prefix+'.stop')])
            nodes[prefix+'.stop']=dict(transitions=[edge(prefix+'.stop.check',dict(path=actor+['status7c'],op='mask',value=0x2000),[math(actor+['stop_ticks'],'sub',value_path=step,bits=8)]),edge(prefix+'.hold')])
            nodes[prefix+'.stop.check']=dict(transitions=[edge(following,dict(path=actor+['stop_ticks'],value=0),[math(actor+['status7c'],'bit_and',0xdfff)]),edge(following)])
            nodes[prefix+'.hold']=dict(transitions=[edge(following,{'any':[dict(path=actor+['status7c'],op='mask',value=0x80),dict(path=actor+['status80'],op='mask',value=0x1000)]}),edge(prefix+'.count',effects=[math(actor+['readiness'],'sub',value_path=step,signed=True)])])
            nodes[prefix+'.count']=dict(transitions=[edge(following,dict(path=actor+['readiness'],op='lte',value=0),[set_(actor+['readiness'],0),set_(actor+['readiness_ready'],1)]),edge(following)])
        flow=dict(id='battle.readiness',auto_start=True,repeatable=True,when=dict(path=own+['time_request'],op='gt',value_path=own+['time_completed']),entry='start',nodes=nodes,on_end=[dict(op='copy',path=own+['time_completed'],value_path=own+['time_request'])],journal_transitions=False)
        return dict(catalog=[flow],initial_world=dict(battle=dict(time_request=0,time_completed=0,time_enabled=False,time_step=0)))

    @staticmethod
    def damage_application():
        """Apply one source damage-result batch to the eleven live battle slots.

        `battle.damage` holds unsigned 16-bit amounts and source result types.
        Base HP/EP/fuel use unsigned 16-bit storage with the source handlers’
        signed intermediate reads retained;
        Gear HP uses unsigned 32-bit storage. Callers supply live formations.
        """
        own=['battle'];nodes={}
        def set_(path,value):return dict(op='set',path=path,value=value)
        def copy(path,value_path,**options):return dict(op='copy',path=path,value_path=value_path,**options)
        def math(path,operator,value=None,value_path=None,bits=32,signed=False):
            return dict(op='math',path=path,operator=operator,bits=bits,signed=signed,**(dict(value_path=value_path) if value_path is not None else dict(value=value)))
        def edge(to=None,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects))
            if when is not None:result['when']=when
            if to is None:result['end']='complete'
            else:result['to']=to
            return result
        def test(path,value,op='eq'):return dict(path=path,value=value,op=op)
        for slot in range(11):
            prefix=f'slot.{slot}';following=f'slot.{slot+1}' if slot<10 else None
            actor=['battle_slots',str(slot)];damage=own+['damage',str(slot)]
            changed=own+['hp_changed',str(slot)];amount=damage+['amount']
            mask=math(own+['damage_result_mask'],'bit_or',1<<slot)
            nodes[prefix]=dict(transitions=[edge(following,test(actor+['filled'],False)),edge(following,test(actor+['status7c'],0x8000,'mask'),[mask]),edge(prefix+'.type')])
            nodes[prefix+'.type']=dict(transitions=[
                edge(prefix+'.hp.damage',{'any':[test(damage+['type'],value) for value in (0,5,7,8)]}),
                edge(prefix+'.ep.damage',{'any':[test(damage+['type'],value) for value in (1,9)]}),
                edge(prefix+'.hp.heal',test(damage+['type'],2)),
                edge(prefix+'.ep.heal',{'all':[test(damage+['type'],3),{'any':[test(actor+['mounted'],False),test(own+['heal_base_stats'],True)]}]}),
                edge(prefix+'.fuel.damage',test(damage+['type'],10)),
                edge(prefix+'.fuel.heal',test(damage+['type'],11)),edge(following)])
            nodes[prefix+'.hp.damage']=dict(transitions=[edge(prefix+'.gear.damage',test(actor+['mounted'],True)),edge(prefix+'.base.damage')])
            for kind,stat,bits,signed in (('base','hp',16,False),('gear','gear_hp',32,False)):
                path=actor+[stat]
                # Subtract in signed 32-bit space before the lethal clamp;
                # never wrap HP back to a positive value on an overkill.
                scratch=own+['scratch']
                nodes[prefix+f'.{kind}.damage']=dict(transitions=[edge(prefix+f'.{kind}.clamp',effects=[copy(scratch,path,bits=bits,signed=True),copy(own+['signed_amount'],amount,bits=16,signed=kind=='base'),math(scratch,'sub',value_path=own+['signed_amount'],signed=True)])])
                nodes[prefix+f'.{kind}.clamp']=dict(transitions=[edge(prefix+'.death',test(scratch,1,'lt'),[set_(path,0)]+([math(actor+['gear_status7c'],'bit_or',0x8000,bits=16)] if kind=='gear' else [])),edge(following,effects=[copy(path,scratch,bits=bits,signed=signed),set_(changed,1)])])
            nodes[prefix+'.death']=dict(transitions=[edge(prefix+'.formation' if slot>2 else following,effects=[mask,math(actor+['status7c'],'bit_or',0x8000,bits=16),set_(changed,1)])])
            if slot>2:
                # Formation counts and member bits are bytes in the original.
                # The source marks only enemy rows here, not party rows.
                choices=[]
                for mounted in (False,True):
                    for row in range(8):
                        formation=['battle_formations',str(row+8+(16 if mounted else 0))]
                        choices.append(edge(following,{'all':[test(actor+['mounted'],mounted),test(actor+['row'],row)]},[
                            math(formation+['count'],'sub',1,bits=8),
                            math(formation+['member_mask'],'clear_bit',value_path=actor+['member'],bits=8)]))
                nodes[prefix+'.formation']=dict(transitions=choices)
            nodes[prefix+'.hp.heal']=dict(transitions=[edge(prefix+'.base.heal',{'any':[test(actor+['mounted'],False),test(own+['heal_base_stats'],True)]}),edge(prefix+'.gear.heal')])
            for kind,stat,maximum,bits,signed in (('base','hp','max_hp',16,False),('gear','gear_hp','gear_max_hp',32,False),('ep','ep','max_ep',16,False),('fuel','fuel','max_fuel',16,False)):
                path=actor+[stat]
                effects=[math(path,'add',value_path=amount,bits=bits,signed=signed)]
                if kind!='ep':effects.append(set_(changed,1))
                nodes[prefix+f'.{kind}.heal']=dict(transitions=[edge(prefix+f'.{kind}.heal.clamp',effects=effects)])
                nodes[prefix+f'.{kind}.heal.clamp']=dict(transitions=[edge(following,dict(path=path,op='gt',value_path=actor+[maximum]),[copy(path,actor+[maximum])]),edge(following)])
            for kind,stat,bits,signed in (('ep','ep',16,False),('fuel','fuel',16,False)):
                scratch=own+['scratch'];signed_amount=own+['signed_amount'];path=actor+[stat]
                nodes[prefix+f'.{kind}.damage']=dict(transitions=[edge(prefix+f'.{kind}.damage.clamp',effects=[copy(signed_amount,amount,bits=16,signed=kind=='ep'),copy(scratch,path,bits=16,signed=kind=='ep'),math(scratch,'sub',value_path=signed_amount,signed=True)])])
                mark=[set_(changed,1)] if kind=='fuel' else []
                nodes[prefix+f'.{kind}.damage.clamp']=dict(transitions=[edge(following,test(scratch,1,'lt'),[set_(path,0)]+mark),edge(following,effects=[copy(path,scratch,bits=bits,signed=signed)]+mark)])
        flow=dict(id='battle.rules.apply_damage',entry='slot.0',auto_start=True,repeatable=True,journal_transitions=False,
                  when=dict(path=own+['damage_request'],op='gt',value_path=own+['damage_completed']),
                  enter=[set_(own+['damage_result_mask'],0)],
                  on_end=[copy(own+['damage_completed'],own+['damage_request'])],nodes=nodes)
        return dict(catalog=[flow],initial_world=dict(battle=dict(damage_request=0,damage_completed=0,damage_result_mask=0,heal_base_stats=False,scratch=0,signed_amount=0,
                    damage={str(i):dict(type=-1,amount=0) for i in range(11)},hp_changed={str(i):0 for i in range(11)})))

    @staticmethod
    def status_duration(attacker,target,group,mask,duration,*,modifier_target=None,state_path=('battle','status_duration')):
        """Retail 800995a0, including low-byte truncation between modifiers.

        The calculation-context target supplies tier modifiers; the recipient
        supplies its own duration trait. They can be different entities.
        Timer zero keeps its existing stop_ticks owner; source timers1..13
        occupy status_timers[0..12]. Caster duration comes from status8a.
        """
        if modifier_target is None:modifier_target=target
        if any(not isinstance(slot,int) or not 0<=slot<11 for slot in (attacker,target,modifier_target)) or not 0<=duration<=255 or not 0<=group<=255 or not 0<=mask<=65535:raise ValueError('Invalid source status-duration arguments.')
        index={(0,0x2000):0,(0,0x1000):1,(2,0x1000):2,(2,0x800):3,(5,0x8000):4,(5,0x4000):5,(7,0x8000):9,(7,0x4000):10,(7,0x1000):11}.get((group,mask))
        if group==9:
            if mask in (0x1000,0x2000,0x4000,0x8000):index=12
            elif mask in (0x100,0x200,0x400,0x800):index=13
        own=list(state_path);actor=['battle_slots',str(target)];value=own+['value'];nodes={}
        if index is None:nodes['start']=dict(transitions=[dict(automatic=True,end='complete')])
        else:
            nodes['start']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=value,value=duration)],to='caster')])
            stages=[('caster',dict(path=['battle_slots',str(attacker),'status8a'],op='mask',value=0x2000),'mul',2)]
            if group in (5,7,9):
                nodes['tiers']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['tiers'],value_path=['battle_slots',str(modifier_target),'status88']),dict(op='math',path=own+['tiers'],operator='bit_or',value_path=['battle_slots',str(modifier_target),'status8a'],bits=16,signed=False)],to='double')])
                stages.extend([('double',dict(path=own+['tiers'],op='mask',value=5),'mul',2),('half',dict(path=own+['tiers'],op='mask',value=10),'div',2),('recipient',dict(path=actor+['status32'],op='mask',value=0x40),'mul',2)])
            for order,(name,condition,operation,factor) in enumerate(stages):
                following='tiers' if name=='caster' and group in (5,7,9) else stages[order+1][0] if order+1<len(stages) else 'store'
                nodes[name]=dict(transitions=[dict(automatic=True,when=condition,effects=[dict(op='math',path=value,operator=operation,value=factor,bits=8,signed=False)],to=following),dict(automatic=True,to=following)])
            timer=actor+(['stop_ticks'] if index==0 else ['status_timers',str(index-1)])
            nodes['store']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=timer,value_path=value,bits=8,signed=False)],end='complete')])
        return dict(id=f'battle.status_duration.{attacker}.{target}.{modifier_target}.{group}.{mask}.{duration}',auto_start=True,repeatable=True,journal_transitions=False,entry='start',
            when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['completed'])]+[dict(path=own+[key],value=item) for key,item in dict(attacker=attacker,target=target,modifier_target=modifier_target,group=group,mask=mask,duration=duration).items()]},
            on_end=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],nodes=nodes)

    @staticmethod
    def on_foot_status_expiration(slot):
        """Retail 800998f4..80099cdc; called once before an on-foot turn.

        Passive masks keep their corresponding active timers from decrementing.
        Stop's timer is deliberately left to the continuous source clock.
        """
        if not isinstance(slot,int) or not 0<=slot<11:raise ValueError('Invalid status-expiration slot.')
        own=['battle','status_expiration'];actor=['battle_slots',str(slot)];nodes={}
        entries=[(1,'status7c',0x1000,None,0x4000),(2,'status80',0x1000,None,0x2000),(3,'status80',0x800,None,0x1000)]
        entries += [(index,'status84',mask,'status86',notice) for index,mask,notice in ((4,0x8000,0x800),(5,0x4000,0x400),(6,0x2000,0x200),(7,0x1000,0x100),(8,0x800,0x80))]
        entries += [(index,'status88',mask,'status8a',notice) for index,mask,notice in ((9,0x8000,0x40),(10,0x4000,0x20),(11,0x1000,0x10))]
        entries += [(12,'status8c',0xf000,'status8e',8),(13,'status8c',0xf00,'status8e',4)]
        for order,(index,status,mask,passive,notice) in enumerate(entries):
            name=f'timer.{index}';following=f'timer.{entries[order+1][0]}' if order+1<len(entries) else 'done';timer=actor+['status_timers',str(index-1)]
            active={'all':[dict(path=actor+[status],op='mask',value=mask)]+([{'not':dict(path=actor+[passive],op='mask',value=mask)}] if passive else [])}
            nodes[name]=dict(transitions=[dict(automatic=True,when=active,effects=[dict(op='math',path=timer,operator='sub',value=1,bits=8,signed=False)],to=name+'.expired'),dict(automatic=True,to=following)])
            cleared=[dict(op='math',path=actor+[status],operator='bit_and',value=65535^mask,bits=16,signed=False),dict(op='math',path=own+['expired_mask'],operator='bit_or',value=notice,bits=16,signed=False)]
            if index==3:cleared.append(dict(op='math',path=actor+['commands_enabled'],operator='bit_and',value=0xffdf,bits=16,signed=False))
            nodes[name+'.expired']=dict(transitions=[dict(automatic=True,when=dict(path=timer,value=0),effects=cleared,to=following),dict(automatic=True,to=following)])
        nodes['done']=dict(transitions=[dict(automatic=True,end='complete')])
        return dict(id=f'battle.status_expiration.{slot}',auto_start=True,repeatable=True,journal_transitions=False,entry='timer.1',
            when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['completed']),dict(path=own+['target'],value=slot),{'not':dict(path=actor+['entity_flags'],op='mask',value=0x80)}]},
            enter=[dict(op='set',path=own+['expired_mask'],value=0)],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],nodes=nodes)

    @staticmethod
    def ability_candidate(slot,include_defeated=False):
        """Retail 80084108: Items/Chi use lifecycle eligibility, not reach.

        Revival mode admits occupied visible candidates regardless of their
        death/block masks; it does not restrict the list to fallen allies.
        """
        if not isinstance(slot,int) or not 0<=slot<11 or not isinstance(include_defeated,bool):raise ValueError('Invalid ability candidate or revival mode.')
        actor=['battle_slots',str(slot)]
        conditions=[dict(path=actor+['filled'],value=True),dict(path=actor+['hidden'],value=False)]
        if not include_defeated:conditions.append({'any':[
            {'all':[dict(path=actor+['mounted'],value=False),{'not':dict(path=actor+['status7c'],op='mask',value=0xc001)}]},
            {'all':[dict(path=actor+['mounted'],value=True),{'not':dict(path=actor+['gear_status7c'],op='mask',value=0xc001)}]},
        ]})
        return {'all':conditions}

    @staticmethod
    def target_navigation():
        """Retail 80084854 direction/distance selection over the ordered view.

        The source reads unsigned 16-bit X/Z coordinates. On that domain the
        SDK's angle-sector boundaries reduce to integer cross products: its
        atan table first reaches 512 at index 1023. Preserve the asymmetric
        diagonal endpoints, signed distance wrap, stable ties and original
        origin even after a nearer candidate has been selected.
        """
        own=['battle','target_navigation'];nodes={}
        nodes['read']=dict(transitions=[dict(automatic=True,when=dict(path=own+['cursor'],op='gte',value=11),end='complete'),dict(automatic=True,effects=[dict(op='copy',path=own+['candidate'],value_path=own+['order'],index_path=own+['cursor'])],to='candidate')])
        nodes['candidate']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['candidate'],op='gte',value=0),dict(path=own+['candidate'],op='ne',value_path=own+['current'])]},effects=[dict(op='copy',path=own+['position'],value_path=['battle_positions'],index_path=own+['candidate'])],to='coordinates'),dict(automatic=True,to='next')])
        coordinates=[]
        for axis in ('x','z'):
            coordinates += [dict(op='copy',path=own+['d'+axis],value_path=own+['position',axis],scale=64,rounding='floor',bits=16,signed=False),dict(op='math',path=own+['d'+axis],operator='sub',value_path=own+['origin_'+axis],bits=32,signed=True),dict(op='copy',path=own+['a'+axis],value_path=own+['d'+axis])]
        nodes['coordinates']=dict(transitions=[dict(automatic=True,effects=coordinates,to='abs_x')])
        for axis,following in (('x','abs_z'),('z','cross')):
            nodes['abs_'+axis]=dict(transitions=[dict(automatic=True,when=dict(path=own+['a'+axis],op='lt',value=0),effects=[dict(op='math',path=own+['a'+axis],operator='mul',value=-1,bits=32,signed=True)],to=following),dict(automatic=True,to=following)])
        products=[]
        for name,axis,factor in (('x_scale','x',1024),('x_cross','x',1023),('z_scale','z',1024),('z_cross','z',1023)):
            products += [dict(op='copy',path=own+[name],value_path=own+['a'+axis]),dict(op='math',path=own+[name],operator='mul',value=factor,bits=32,signed=True)]
        nodes['cross']=dict(transitions=[dict(automatic=True,effects=products,to='sector')])
        xpositive=dict(path=own+['dx'],op='gte',value=0);xnegative=dict(path=own+['dx'],op='lt',value=0)
        zpositive=dict(path=own+['dz'],op='gte',value=0);znegative=dict(path=own+['dz'],op='lt',value=0)
        below=dict(path=own+['z_scale'],op='lt',value_path=own+['x_cross']);above=dict(path=own+['x_scale'],op='lt',value_path=own+['z_cross'])
        zero={'all':[dict(path=own+['dx'],value=0),dict(path=own+['dz'],value=0)]}
        sectors=(
            {'any':[zero,{'all':[xpositive,zpositive,below]},{'all':[xpositive,znegative,{'not':above}]}]},
            {'any':[{'all':[xpositive,znegative,above]},{'all':[xnegative,znegative,{'not':below}]}]},
            {'any':[{'all':[xnegative,zpositive,{'not':above}]},{'all':[xnegative,znegative,below]}]},
            {'any':[{'all':[xpositive,zpositive,{'not':below},{'not':zero}]},{'all':[xnegative,zpositive,above]}]},
        )
        nodes['sector']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['direction'],value=direction),sector]},to='distance') for direction,sector in enumerate(sectors)]+[dict(automatic=True,to='next')])
        nodes['distance']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['distance'],value_path=own+['dx']),dict(op='math',path=own+['distance'],operator='mul',value_path=own+['dx'],bits=32,signed=True),dict(op='copy',path=own+['z_squared'],value_path=own+['dz']),dict(op='math',path=own+['z_squared'],operator='mul',value_path=own+['dz'],bits=32,signed=True),dict(op='math',path=own+['distance'],operator='add',value_path=own+['z_squared'],bits=32,signed=True)],to='compare')])
        nodes['compare']=dict(transitions=[dict(automatic=True,when=dict(path=own+['distance'],op='lt',value_path=own+['best']),effects=[dict(op='copy',path=own+['best'],value_path=own+['distance']),dict(op='copy',path=own+['selected'],value_path=own+['candidate'])],to='next'),dict(automatic=True,to='next')])
        nodes['next']=dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=own+['cursor'],value=1)],to='read')])
        enter=[dict(op='copy',path=own+['selected'],value_path=own+['current']),dict(op='set',path=own+['cursor'],value=0),dict(op='set',path=own+['best'],value=0xffffff),dict(op='copy',path=own+['position'],value_path=['battle_positions'],index_path=own+['current'])]
        enter += [dict(op='copy',path=own+['origin_'+axis],value_path=own+['position',axis],scale=64,rounding='floor',bits=16,signed=False) for axis in ('x','z')]
        flow=dict(id='battle.target_navigation',auto_start=True,repeatable=True,journal_transitions=False,entry='read',when=dict(path=own+['requested'],op='gt',value_path=own+['completed']),enter=enter,on_end=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],nodes=nodes)
        state=dict(requested=0,completed=0,current=-1,direction=0,order=[-1]*11,selected=-1,cursor=0,candidate=-1,best=0xffffff,distance=0,z_squared=0,position={},origin_x=0,origin_z=0,dx=0,dz=0,ax=0,az=0,x_scale=0,x_cross=0,z_scale=0,z_cross=0)
        return dict(catalog=[flow],initial_world=dict(battle=dict(target_navigation=state)))

    @staticmethod
    def ability_targeting(descriptor,actor):
        """Ordinary Item/Chi candidate initialization, retail 80084de4.

        The caller owns target movement and confirmation. This normal selector
        uses 80084548, not the separate forced-target 80084750 branch. Revival
        first gathers visible candidates, then removes the living and defaults
        to the last fallen candidate. Self-only descriptors override that list.
        """
        if not isinstance(actor,int) or not 0<=actor<3 or not isinstance(descriptor,int) or not 0<=descriptor<=65535 or descriptor&~0xf001:raise ValueError('Unconverted ability target descriptor or caster.')
        revival=bool(descriptor&0x8000);self_only=bool(descriptor&0x4000) and not revival
        primary=tuple(range(3,11)) if descriptor&0x1000 else tuple(range(3))
        secondary=tuple(range(3)) if descriptor&0x1000 else tuple(range(3,11))
        slots=primary+(secondary if descriptor&0x2000 else ())
        if revival:slots=tuple(sorted(slots)) # The source's second pass rescans absolute slots.
        own=['battle','ability_targeting'];nodes={}
        for index,slot in enumerate(slots):
            name=f'slot.{slot}';following=f'slot.{slots[index+1]}' if index+1<len(slots) else 'done';recipient=['battle_slots',str(slot)]
            nodes[name]=dict(transitions=[dict(automatic=True,when=BattleRulesCompiler.ability_candidate(slot,revival),effects=[dict(op='add',path=own+['candidate_count'],value=1)],to=name+'.eligible'),dict(automatic=True,to=following)])
            effects=[dict(op='array_set',path=own+['order'],index_path=own+['count'],value=slot),dict(op='add',path=own+['count'],value=1),dict(op='math',path=own+['mask'],operator='bit_or',value=1<<slot,bits=16,signed=False)]
            if revival:effects.append(dict(op='set',path=own+['default'],value=slot))
            fallen={'any':[{'all':[dict(path=recipient+['mounted'],value=False),dict(path=recipient+['status7c'],op='mask',value=0x8000)]},{'all':[dict(path=recipient+['mounted'],value=True),dict(path=recipient+['gear_status7c'],op='mask',value=0x8000)]}]}
            nodes[name+'.eligible']=dict(transitions=[dict(automatic=True,**(dict(when=fallen) if revival else {}),effects=effects,to=following)]+([dict(automatic=True,to=following)] if revival else []))
        ending=[dict(op='set',path=own+['default'],value=actor),dict(op='set',path=own+['mask'],value=1<<actor),dict(op='set',path=own+['order'],value=[-1]*11),dict(op='set',path=own+['count'],value=0)] if self_only else [] if revival else [dict(op='copy',path=own+['default'],value_path=own+['order','0'])]
        nodes['done']=dict(transitions=[dict(automatic=True,effects=ending,end='complete')])
        flow=dict(id=f'battle.ability_targeting.{descriptor}.{actor}',auto_start=True,repeatable=True,journal_transitions=False,entry=f'slot.{slots[0]}',when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['completed']),dict(path=own+['descriptor'],value=descriptor),dict(path=own+['actor'],value=actor)]},
            enter=[dict(op='set',path=own+['order'],value=[-1]*11),dict(op='set',path=own+['count'],value=0),dict(op='set',path=own+['candidate_count'],value=0),dict(op='set',path=own+['mask'],value=0),dict(op='set',path=own+['default'],value=-1)],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],nodes=nodes)
        return dict(catalog=[flow],initial_world=dict(battle=dict(ability_targeting=dict(requested=0,completed=0,descriptor=0,actor=-1,order=[-1]*11,count=0,candidate_count=0,mask=0,default=-1))))

    @staticmethod
    def item_inventory():
        """Retail 801e4cd0 ordinary inventory build, without quantity copies.

        Clean and clamp the canonical 150-slot bank, preserving its ordering.
        The fixed 48-cell battle menu contains identities only; quantities stay
        in the campaign inventory. The separate Billy ammunition bank is not
        part of this ordinary-consumable list.
        """
        own=['battle','items','inventory'];slots=['inventory_slots','0'];nodes={}
        nodes['read']=dict(transitions=[dict(automatic=True,when=dict(path=own+['cursor'],op='gte',value=150),end='complete'),dict(automatic=True,effects=[dict(op='copy',path=own+['item'],value_path=slots,index_path=own+['cursor'])],to='occupied')])
        nodes['occupied']=dict(transitions=[dict(automatic=True,when=dict(path=own+['item'],op='gt',value=0),effects=[dict(op='copy',path=own+['quantity'],value_path=['inventory'],index_path=own+['item'],default=0)],to='quantity'),dict(automatic=True,to='next')])
        nodes['quantity']=dict(transitions=[dict(automatic=True,when=dict(path=own+['quantity'],value=0),effects=[dict(op='array_set',path=slots,index_path=own+['cursor'],value=-1)],to='next'),dict(automatic=True,when=dict(path=own+['quantity'],op='gt',value=99),effects=[dict(op='set',path=own+['quantity'],value=99),dict(op='copy',path=['inventory'],target_index_path=own+['item'],value_path=own+['quantity'])],to='collect'),dict(automatic=True,to='collect')])
        nodes['collect']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['item'],op='lte',value=48),dict(path=own+['count'],op='lt',value=48)]},effects=[dict(op='array_set',path=own+['order'],index_path=own+['count'],value_path=own+['item']),dict(op='add',path=own+['count'],value=1)],to='next'),dict(automatic=True,to='next')])
        nodes['next']=dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=own+['cursor'],value=1)],to='read')])
        flow=dict(id='battle.items.inventory',auto_start=True,repeatable=True,journal_transitions=False,entry='read',when=dict(path=own+['requested'],op='gt',value_path=own+['completed']),
            enter=[dict(op='set',path=own+['order'],value=[0]*48),dict(op='set',path=own+['count'],value=0),dict(op='set',path=own+['cursor'],value=0)],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],nodes=nodes)
        return dict(catalog=[flow],initial_world=dict(battle=dict(items=dict(inventory=dict(requested=0,completed=0,order=[0]*48,count=0,cursor=0,item=0,quantity=0)))))

    @staticmethod
    def item_selection(records,party):
        """Source 8008bed8 list navigation and provisional target handoff.

        The source list is two columns by eight visible rows, with 48 cells
        including empty cells. Target cancellation reopens the same selection.
        Native events own its display and pointer clock. Calculation and
        playback must be linked before enabling it in a playable encounter.
        """
        from copy import deepcopy
        import struct
        if len(records)<48*16 or not party or any(slot not in range(3) for slot in party):raise ValueError('Invalid ordinary item table or command slots.')
        own=['battle','items','menu'];controls=['battle','controls'];buttons=['input','pressed'];view=['battle','items','inventory'];nodes={};actions={}
        for slot in party:
            actor=['battle_slots',str(slot)]
            actions[f'battle.items.open.{slot}']=dict(when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['stage'],value='idle'),dict(path=controls+['enabled'],value=True),dict(path=controls+['menu_enabled'],value=True),dict(path=controls+['ready'],value=True),dict(path=controls+['menu'],value=4),dict(path=['battle','phase'],value='player'),dict(path=['battle','active_slot'],value=slot),{'not':dict(path=actor+['commands_enabled'],op='mask',value=0x20)},dict(path=view+['completed'],value_path=view+['requested'])]},effects=[dict(op='set',path=controls+['ready'],value=False),dict(op='set',path=controls+['menu_enabled'],value=False),dict(op='set',path=own+['pointer'],value=4),dict(op='set',path=own+['counter'],value=0),dict(op='set',path=own+['feedback_target'],value=-1),dict(op='set',path=own+['feedback_descriptor'],value=-1),dict(op='set',path=own+['camera_actors'],value={}),dict(op='set',path=own+['shown'],value=False),dict(op='set',path=own+['actor'],value=slot),dict(op='set',path=own+['stage'],value='list'),dict(op='set',path=own+['cursor'],value=0),dict(op='set',path=own+['scroll'],value=0),dict(op='copy',path=own+['seen'],value_path=['input','serial'])])
        actions['battle.items.cancel_target']=dict(when=dict(path=own+['stage'],value='targeting'),effects=[dict(op='set',path=own+['restore_pending'],value=True),dict(op='set',path=own+['stage'],value='list'),dict(op='set',path=own+['target_ready'],value=False),dict(op='copy',path=own+['seen'],value_path=['input','serial'])])
        nodes['index']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['seen'],value_path=['input','serial']),dict(op='copy',path=own+['index'],value_path=own+['scroll']),dict(op='math',path=own+['index'],operator='mul',value=2,bits=32,signed=True),dict(op='math',path=own+['index'],operator='add',value_path=own+['cursor'],bits=32,signed=True)],to='input')])
        edges=[]
        for button,higher,delta,operation,bound in ((0x2000,0,1,'lt',47),(0x4000,0x2000,2,'lt',46),(0x8000,0x6000,-1,'gt',0),(0x1000,0xe000,-2,'gte',2)):
            edges.append(dict(automatic=True,when={'all':[dict(path=buttons,op='mask',value=button),{'not':dict(path=buttons,op='mask',value=higher)},dict(path=own+['index'],op=operation,value=bound)]},effects=[dict(op='add',path=own+['cursor'],value=delta)],to='scroll'))
        edges += [dict(automatic=True,when={'all':[dict(path=buttons,op='mask',value=0x40),{'not':dict(path=buttons,op='mask',value=0xf020)}]},effects=[dict(op='set',path=own+['stage'],value='idle'),dict(op='set',path=controls+['ready'],value=True),dict(op='set',path=controls+['menu_enabled'],value=True)],end='cancelled'),dict(automatic=True,when={'all':[dict(path=buttons,op='mask',value=0x20),{'not':dict(path=buttons,op='mask',value=0xf000)},{'any':[dict(path=buttons,op='mask',value=0x20),{'not':dict(path=buttons,op='mask',value=0x40)}]}]},effects=[dict(op='copy',path=own+['item'],value_path=view+['order'],index_path=own+['index'])],to='selected'),dict(automatic=True,end='complete')]
        nodes['input']=dict(transitions=edges)
        nodes['scroll']=dict(transitions=[dict(automatic=True,when=dict(path=own+['cursor'],op='gte',value=16),effects=[dict(op='add',path=own+['cursor'],value=-2),dict(op='add',path=own+['scroll'],value=1)],end='complete'),dict(automatic=True,when=dict(path=own+['cursor'],op='lt',value=0),effects=[dict(op='add',path=own+['cursor'],value=2),dict(op='add',path=own+['scroll'],value=-1)],end='complete'),dict(automatic=True,end='complete')])
        nodes['selected']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['item'],op='gt',value=0),dict(path=own+['item'],op='lt',value=48)]},effects=[dict(op='copy',path=own+['descriptor'],value_path=own+['descriptors'],index_path=own+['item']),dict(op='set',path=own+['stage'],value='targeting'),dict(op='set',path=own+['target_pending'],value=True),dict(op='set',path=own+['target_ready'],value=False),dict(op='set',path=own+['shown'],value=False)],commands=[dict(type='screen.quads.close',args=dict(key='battle.items.list'))],end='complete'),dict(automatic=True,end='empty')])
        flow=dict(id='battle.items.selection',auto_start=True,repeatable=True,journal_transitions=False,entry='index',when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['stage'],value='list'),dict(path=['input','serial'],op='gt',value_path=own+['seen'])]},nodes=nodes)
        state=dict(enabled=False,stage='idle',actor=-1,cursor=0,scroll=0,index=0,item=0,descriptor=0,seen=0,target_pending=False,target_ready=False,target=-1,descriptors={str(i):struct.unpack_from('<H',records,i*16+4)[0] for i in range(48)})
        catalog=[flow];target=['battle','ability_targeting'];initial={}
        for descriptor in sorted(set(state['descriptors'].values())):
            for caster in party:
                package=BattleRulesCompiler.ability_targeting(descriptor,caster);catalog.extend(package['catalog']);initial.update(package['initial_world']['battle'])
        catalog.append(dict(id='battle.items.initialize_targets',auto_start=True,repeatable=True,journal_transitions=False,entry='request',when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['stage'],value='targeting'),dict(path=own+['target_pending'],value=True)]},nodes={
            'request':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['target_pending'],value=False),dict(op='copy',path=target+['descriptor'],value_path=own+['descriptor']),dict(op='copy',path=target+['actor'],value_path=own+['actor']),dict(op='add',path=target+['requested'],value=1)],to='wait')]),
            'wait':dict(transitions=[dict(automatic=True,when=dict(path=target+['completed'],value_path=target+['requested']),effects=[dict(op='copy',path=own+['target'],value_path=target+['default'])],to='ready')]),
            'ready':dict(transitions=[dict(automatic=True,when=dict(path=own+['target'],value=-1),effects=[dict(op='set',path=own+['restore_pending'],value=True),dict(op='set',path=own+['stage'],value='list')],end='unavailable'),dict(automatic=True,effects=[dict(op='set',path=own+['target_ready'],value=True)],end='complete')]),
        }))
        nav=['battle','target_navigation'] # Shared provider is installed once by the encounter linker.
        actions['battle.items.confirm_target']=dict(when={'all':[dict(path=own+['stage'],value='targeting'),dict(path=own+['target_ready'],value=True),dict(path=own+['target'],op='gte',value=0)]},effects=[dict(op='set',path=own+['stage'],value='confirming'),dict(op='set',path=own+['target_ready'],value=False)])
        target_nodes={};target_edges=[]
        for direction,(button,higher) in enumerate(((0x2000,0),(0x4000,0x2000),(0x8000,0x6000),(0x1000,0xe000))):
            target_edges.append(dict(automatic=True,when={'all':[dict(path=buttons,op='mask',value=button),{'not':dict(path=buttons,op='mask',value=higher)}]},effects=[dict(op='copy',path=nav+['order'],value_path=target+['order']),dict(op='copy',path=nav+['current'],value_path=own+['target']),dict(op='set',path=nav+['direction'],value=direction),dict(op='add',path=nav+['requested'],value=1),dict(op='set',path=own+['target_ready'],value=False)],to='moved'))
        target_edges += [dict(automatic=True,when={'all':[dict(path=buttons,op='mask',value=0x40),{'not':dict(path=buttons,op='mask',value=0xf020)}]},effects=actions['battle.items.cancel_target']['effects'],end='cancelled'),dict(automatic=True,when={'all':[dict(path=buttons,op='mask',value=0x20),{'not':dict(path=buttons,op='mask',value=0xf000)}]},effects=actions['battle.items.confirm_target']['effects'],end='confirmed'),dict(automatic=True,end='complete')]
        target_nodes['input']=dict(transitions=target_edges)
        target_nodes['moved']=dict(transitions=[dict(automatic=True,when=dict(path=nav+['completed'],value_path=nav+['requested']),effects=[dict(op='set',path=own+['target_bit'],value=1),dict(op='math',path=own+['target_bit'],operator='shift_left',value_path=nav+['selected'],bits=16,signed=False)],to='eligible')])
        target_nodes['eligible']=dict(transitions=[dict(automatic=True,when=dict(path=target+['mask'],op='mask',value_path=own+['target_bit']),effects=[dict(op='copy',path=own+['target'],value_path=nav+['selected']),dict(op='set',path=own+['target_ready'],value=True)],end='complete'),dict(automatic=True,effects=[dict(op='set',path=own+['target_ready'],value=True)],end='complete')])
        catalog.append(dict(id='battle.items.target_input',auto_start=True,repeatable=True,journal_transitions=False,entry='input',when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['stage'],value='targeting'),dict(path=own+['target_ready'],value=True),dict(path=['input','serial'],op='gt',value_path=own+['seen'])]},enter=[dict(op='copy',path=own+['seen'],value_path=['input','serial'])],nodes=target_nodes))
        catalog.append(dict(id='battle.items.confirm_target',auto_start=True,repeatable=True,journal_transitions=False,entry='mask',when=dict(path=own+['stage'],value='confirming'),on_end=[dict(op='set',path=own+['stage'],value='committed'),dict(op='add',path=own+['commit_requested'],value=1)],nodes={'mask':dict(transitions=[dict(automatic=True,when=dict(path=own+['descriptor'],op='mask',value=7),effects=[dict(op='copy',path=own+['committed_mask'],value_path=target+['mask'])],end='complete'),dict(automatic=True,effects=[dict(op='set',path=own+['committed_mask'],value=1),dict(op='math',path=own+['committed_mask'],operator='shift_left',value_path=own+['target'],bits=16,signed=False)],end='complete')])}))
        # Source 80085084 fits only the selected recipients. Cancellation
        # (8008bc98) returns to the user and its remembered attack target.
        camera_command=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND);camera_command['args_from']=dict(actors=own+['camera_actors'])
        feedback_nodes={'mask':dict(transitions=[dict(automatic=True,when=dict(path=own+['descriptor'],op='mask',value=7),effects=[dict(op='copy',path=own+['feedback_mask'],value_path=target+['mask'])],to='slot.0'),dict(automatic=True,effects=[dict(op='set',path=own+['feedback_mask'],value=1),dict(op='math',path=own+['feedback_mask'],operator='shift_left',value_path=own+['target'],bits=16,signed=False)],to='slot.0')])}
        for slot in range(11):
            following=f'slot.{slot+1}' if slot<10 else 'present'
            feedback_nodes[f'slot.{slot}']=dict(transitions=[dict(automatic=True,when=dict(path=own+['feedback_mask'],op='mask',value=1<<slot),effects=[dict(op='set',path=own+['camera_actors',str(slot)],value=slot)],to=following),dict(automatic=True,to=following)])
        feedback_nodes['present']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=own+['feedback_target'],value_path=own+['target']),dict(op='copy',path=own+['feedback_descriptor'],value_path=own+['descriptor']),dict(op='copy',path=['battle','target_markers','mask'],value_path=own+['feedback_mask'])],commands=[deepcopy(camera_command)],end='complete')])
        catalog.append(dict(id='battle.items.target_camera',auto_start=True,repeatable=True,journal_transitions=False,entry='mask',when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['stage'],value='targeting'),dict(path=own+['target_ready'],value=True),{'any':[dict(path=own+['target'],op='ne',value_path=own+['feedback_target']),dict(path=own+['descriptor'],op='ne',value_path=own+['feedback_descriptor'])]}]},enter=[dict(op='set',path=own+['camera_actors'],value={})],nodes=feedback_nodes))
        restore_nodes={}
        for index,slot in enumerate(party):
            following=f'actor.{party[index+1]}' if index+1<len(party) else 'present'
            remembered=['battle_slots',str(slot),'current_target']
            restore_nodes[f'actor.{slot}']=dict(transitions=[dict(automatic=True,when=dict(path=own+['actor'],value=slot),effects=[dict(op='set',path=own+['camera_actors'],value={str(slot):slot})],to=f'actor.{slot}.target'),dict(automatic=True,to=following)])
            restore_nodes[f'actor.{slot}.target']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=remembered,op='gte',value=0),dict(path=remembered,op='lt',value=11)]},effects=[dict(op='copy',path=own+['camera_actors'],target_index_path=remembered,value_path=remembered),dict(op='set',path=['battle','target_markers','mask'],value=1),dict(op='math',path=['battle','target_markers','mask'],operator='shift_left',value_path=remembered,bits=16,signed=False)],to='present'),dict(automatic=True,to='present')])
        restore_nodes['present']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['restore_pending'],value=False),dict(op='set',path=own+['feedback_target'],value=-1),dict(op='set',path=own+['feedback_descriptor'],value=-1)],commands=[deepcopy(camera_command)],end='complete')])
        catalog.append(dict(id='battle.items.restore_camera',auto_start=True,repeatable=True,journal_transitions=False,entry=f'actor.{party[0]}',when=dict(path=own+['restore_pending'],value=True),nodes=restore_nodes))
        # 80090b90 advances the five pointer drawings once per three menu
        # calls. Battle presentation ticks own this clock; display FPS does
        # not. A hidden list retains its counter and resumes with one call.
        clock=['presentation','actor_tick']
        display_nodes={
            'elapsed':dict(transitions=[dict(automatic=True,when=dict(path=own+['shown'],value=False),effects=[dict(op='set',path=own+['elapsed'],value=1)],to='counter'),dict(automatic=True,effects=[dict(op='copy',path=own+['elapsed'],value_path=clock),dict(op='math',path=own+['elapsed'],operator='sub',value_path=own+['clock_seen'],bits=32,signed=True)],to='counter')]),
            'counter':dict(transitions=[dict(automatic=True,effects=[
                dict(op='math',path=own+['counter'],operator='add',value_path=own+['elapsed'],bits=32,signed=False),
                dict(op='copy',path=own+['steps'],value_path=own+['counter']),dict(op='math',path=own+['steps'],operator='div',value=3,bits=32,signed=False),
                dict(op='copy',path=own+['quotient'],value_path=own+['steps']),dict(op='math',path=own+['quotient'],operator='mul',value=3,bits=32,signed=False),dict(op='math',path=own+['counter'],operator='sub',value_path=own+['quotient'],bits=32,signed=False),
                dict(op='copy',path=own+['quotient'],value_path=own+['steps']),dict(op='math',path=own+['quotient'],operator='div',value=5,bits=32,signed=False),dict(op='math',path=own+['quotient'],operator='mul',value=5,bits=32,signed=False),dict(op='math',path=own+['steps'],operator='sub',value_path=own+['quotient'],bits=32,signed=False),
                dict(op='math',path=own+['pointer'],operator='sub',value_path=own+['steps'],bits=32,signed=True),dict(op='copy',path=own+['clock_seen'],value_path=clock),
            ],to='wrap')]),
            'wrap':dict(transitions=[dict(automatic=True,when=dict(path=own+['pointer'],op='lt',value=0),effects=[dict(op='add',path=own+['pointer'],value=5)],to='changed'),dict(automatic=True,to='changed')]),
            'changed':dict(transitions=[dict(automatic=True,when={'any':[dict(path=own+['shown'],value=False)]+[dict(path=own+[name],op='ne',value_path=own+['draw_'+name]) for name in ('cursor','scroll','pointer')]},to='draw'),dict(automatic=True,end='complete')]),
            'draw':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['shown'],value=True)]+[dict(op='copy',path=own+['draw_'+name],value_path=own+[name]) for name in ('cursor','scroll','pointer')],commands=[dict(type='battle.items_menu',args=dict(key='battle.items.list'),args_from=dict(order=view+['order'],quantities=['inventory'],cursor=own+['cursor'],scroll=own+['scroll'],pointer=own+['pointer']))],end='complete')]),
        }
        refresh={'any':[dict(path=own+['shown'],value=False),dict(path=clock,op='gt',value_path=own+['clock_seen'])]+[dict(path=own+[name],op='ne',value_path=own+['draw_'+name]) for name in ('cursor','scroll')]}
        catalog.append(dict(id='battle.items.display',auto_start=True,repeatable=True,journal_transitions=False,entry='elapsed',when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['stage'],value='list'),refresh]},nodes=display_nodes))
        catalog.append(dict(id='battle.items.display.close',auto_start=True,repeatable=True,journal_transitions=False,entry='close',when={'all':[dict(path=own+['shown'],value=True),{'any':[dict(path=own+['enabled'],value=False),dict(path=own+['stage'],op='ne',value='list')]}]},nodes={'close':dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['shown'],value=False)],commands=[dict(type='screen.quads.close',args=dict(key='battle.items.list'))],end='complete')])}))
        state.update(feedback_target=-1,feedback_descriptor=-1,feedback_mask=0,restore_pending=False,camera_actors={},target_bit=0,commit_requested=0,committed_mask=0,shown=False,pointer=4,counter=0,clock_seen=0,elapsed=0,steps=0,quotient=0,draw_cursor=-1,draw_scroll=-1,draw_pointer=-1)
        initial['items']=dict(menu=state);initial['target_markers']=dict(mask=0)
        return dict(catalog=catalog,actions=actions,initial_world=dict(battle=initial,presentation=dict(actor_tick=0)))

    @staticmethod
    def target_markers(colors,slots):
        """Original 800bcfac cursor update, emitted as source-clocked native flows."""
        if len(colors)!=64 or any(not isinstance(color,int) or not 128<=color<=255 for color in colors):raise ValueError('Invalid original target highlight cycle.')
        slots=tuple(slots)
        if len(set(slots))!=len(slots) or any(slot not in range(11) for slot in slots):raise ValueError('Invalid target-marker slots.')
        own=['battle','target_markers'];clock=['presentation','actor_tick'];catalog=[];states={}
        for slot in slots:
            state=own+['slots',str(slot)];marker=str(9000+slot);actor=str(slot)
            states[actor]=dict(visible=False,age=0,clock=0,elapsed=0,offset=0,angle=0,phase=0,color=1)
            selected={'all':[dict(path=own+['mask'],op='mask',value=1<<slot),dict(path=['battle_slots',actor,'filled'],value=True)]}
            nodes={
                'select':dict(transitions=[dict(automatic=True,when=selected,to='show'),dict(automatic=True,to='hide')]),
                'show':dict(transitions=[dict(automatic=True,when=dict(path=state+['visible'],value=False),effects=[dict(op='set',path=state+['visible'],value=True),dict(op='set',path=state+['age'],value=0),dict(op='copy',path=state+['clock'],value_path=clock),dict(op='add',path=state+['clock'],value=-1),dict(op='copy',path=state+['offset'],value_path=['battle_slots',actor,'frame_height']),dict(op='add',path=state+['offset'],value=32),dict(op='copy',path=state+['offset'],value_path=state+['offset'],scale=1/64)],commands=[dict(type='actor.visible',args=dict(actor=marker,visible=True))],to='tick'),dict(automatic=True,to='tick')]),
                'hide':dict(transitions=[dict(automatic=True,when=dict(path=state+['visible'],value=True),effects=[dict(op='set',path=state+['visible'],value=False)],commands=[dict(type='actor.visible',args=dict(actor=marker,visible=False)),dict(type='sprite.style',args=dict(actor=actor,red=1,green=1,blue=1))],end='complete'),dict(automatic=True,end='complete')]),
                'tick':dict(transitions=[dict(automatic=True,when=dict(path=clock,op='gt',value_path=state+['clock']),effects=[
                    dict(op='copy',path=state+['elapsed'],value_path=clock),dict(op='math',path=state+['elapsed'],operator='sub',value_path=state+['clock'],bits=32,signed=False),dict(op='math',path=state+['age'],operator='add',value_path=state+['elapsed'],bits=32,signed=False),dict(op='copy',path=state+['clock'],value_path=clock),
                    dict(op='copy',path=state+['phase'],value_path=state+['age']),dict(op='math',path=state+['phase'],operator='bit_and',value=63,bits=32,signed=False),dict(op='copy',path=state+['color'],value_path=own+['colors'],index_path=state+['phase']),dict(op='copy',path=state+['color'],value_path=state+['color'],scale=1/128),
                    dict(op='copy',path=state+['angle'],value_path=state+['age']),dict(op='math',path=state+['angle'],operator='bit_and',value=255,bits=32,signed=False),dict(op='copy',path=state+['angle'],value_path=state+['angle'],scale=math.tau/256),
                ],commands=[dict(type='actor.attach',args=dict(actor=marker,target=actor,follow=False,position_quantum=1/64,position_rounding=['floor','ceil','floor']),args_from=dict(offset_y=state+['offset'])),dict(type='actor.model_rotation',args=dict(actor=marker,axis='y'),args_from=dict(radians=state+['angle'])),dict(type='sprite.style',args=dict(actor=actor),args_from={channel:state+['color'] for channel in ('red','green','blue')})],end='complete'),dict(automatic=True,end='complete')]),
            }
            changed={'any':[{'all':[selected,dict(path=state+['visible'],value=False)]},{'all':[{'not':selected},dict(path=state+['visible'],value=True)]},{'all':[dict(path=state+['visible'],value=True),dict(path=clock,op='gt',value_path=state+['clock'])]}]}
            catalog.append(dict(id=f'battle.target_marker.{slot}',auto_start=True,repeatable=True,journal_transitions=False,entry='select',when={'all':[dict(path=own+['enabled'],value=True),dict(path=own+['ready'],value=True),changed]},nodes=nodes))
        return dict(catalog=catalog,initial_world=dict(battle=dict(target_markers=dict(enabled=False,ready=False,mask=0,colors={str(i):color for i,color in enumerate(colors)},slots=states))),actions={'battle.target_markers':dict(when={'all':[dict(scope='facts',path=['mask'],op='gte',value=0),dict(scope='facts',path=['mask'],op='lte',value=2047)]},effects=[dict(op='copy',path=own+['mask'],scope='facts',value_path=['mask'],rounding='floor',bits=16,signed=False)])})

    @staticmethod
    def item_consumption():
        """Commit the original post-calculation quantity decrement once.

        The selected item stays in the canonical campaign inventory. The UI's
        compact list is a view, so empty stacks clear their actual ordered slot
        rather than an index in that view. A rejected Gear target spends no item.
        """
        own=['battle','items'];slots=['inventory_slots','0'];nodes={}
        nodes['check']=dict(transitions=[dict(automatic=True,when=dict(path=own+['result_mask'],op='mask',value=0x8000),to='done'),dict(automatic=True,effects=[dict(op='copy',path=own+['quantity'],value_path=['inventory'],index_path=own+['item'],default=0),dict(op='array_find',path=own+['inventory_slot'],value_path=slots,needle_path=own+['item'])],to='quantity')])
        nodes['quantity']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=own+['quantity'],op='gt',value=0),dict(path=own+['inventory_slot'],op='gte',value=0)]},effects=[dict(op='math',path=own+['quantity'],operator='sub',value=1,bits=8,signed=False),dict(op='copy',path=['inventory'],target_index_path=own+['item'],value_path=own+['quantity'])],to='empty'),dict(automatic=True,effects=[dict(op='set',path=own+['consume_failed'],value=True)],to='done')])
        nodes['empty']=dict(transitions=[dict(automatic=True,when=dict(path=own+['quantity'],value=0),effects=[dict(op='array_set',path=slots,index_path=own+['inventory_slot'],value=-1)],to='view'),dict(automatic=True,to='done')])
        nodes['view']=dict(transitions=[dict(automatic=True,when=dict(path=own+['inventory','order'],op='exists',value=True),effects=[dict(op='array_find',path=own+['menu_slot'],value_path=own+['inventory','order'],needle_path=own+['item'])],to='view.clear'),dict(automatic=True,to='done')])
        nodes['view.clear']=dict(transitions=[dict(automatic=True,when=dict(path=own+['menu_slot'],op='gte',value=0),effects=[dict(op='array_set',path=own+['inventory','order'],index_path=own+['menu_slot'],value=0)],to='view.count'),dict(automatic=True,to='done')])
        nodes['view.count']=dict(transitions=[dict(automatic=True,when=dict(path=own+['inventory','count'],op='gt',value=0),effects=[dict(op='add',path=own+['inventory','count'],value=-1)],to='done'),dict(automatic=True,to='done')])
        nodes['done']=dict(transitions=[dict(automatic=True,end='complete')])
        flow=dict(id='battle.item.consume',auto_start=True,repeatable=True,journal_transitions=False,
            when={'all':[dict(path=own+['consume_requested'],op='gt',value_path=own+['consume_completed']),dict(path=own+['completed'],value_path=own+['requested'])]},entry='check',
            enter=[dict(op='copy',path=own+['consume_running'],value_path=own+['consume_requested']),dict(op='set',path=own+['consume_failed'],value=False)],
            on_end=[dict(op='copy',path=own+['consume_completed'],value_path=own+['consume_running'])],nodes=nodes)
        return dict(catalog=[flow],initial_world=dict(battle=dict(items=dict(consume_requested=0,consume_running=0,consume_completed=0,consume_failed=False,quantity=0,inventory_slot=-1,menu_slot=-1))))

    @staticmethod
    def item_transaction(record,item_id,*,attacker=None,modifier_target=None):
        """Calculate, consume once and apply a confirmed ordinary-item batch.

        Retail 80098c6c visits selected slots in ascending order. The duration
        calculator's existing attacker/context target are explicit inputs;
        neither is silently replaced by each recipient. The shared consumption
        and damage-application providers must be installed once by the caller.
        This boundary does not acknowledge animation playback or finish a turn.
        """
        import struct
        if len(record)!=16 or not 1<=item_id<48:raise ValueError('Invalid ordinary-item transaction record.')
        flags=struct.unpack_from('<H',record,10)[0];timed=not flags&0xc000 and bool(flags&0xe00)
        if timed and (not isinstance(attacker,int) or not 0<=attacker<11 or not isinstance(modifier_target,int) or not 0<=modifier_target<11):raise ValueError('Timed item batches require explicit calculation context slots.')
        parameters=dict(attacker=attacker,modifier_target=modifier_target) if timed else {}
        catalog=[BattleRulesCompiler.item_effect(record,slot,item_id,**parameters) for slot in range(11)]
        items=['battle','items'];own=items+['batch'];nodes={}
        nodes['stock']=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=items+['quantity'],value_path=['inventory'],index_path=items+['item'],default=0),dict(op='array_find',path=items+['inventory_slot'],value_path=['inventory_slots','0'],needle_path=items+['item'])],to='available')])
        nodes['available']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=items+['quantity'],op='gt',value=0),dict(path=items+['inventory_slot'],op='gte',value=0)]},effects=[dict(op='set',path=own+['stage'],value='calculating'),dict(op='set',path=['battle','damage'],value={str(slot):dict(type=-1,amount=0) for slot in range(11)})],to='slot.0'),dict(automatic=True,effects=[dict(op='set',path=own+['failed'],value=True),dict(op='set',path=own+['stage'],value='unavailable')],end='unavailable')])
        for slot in range(11):
            name=f'slot.{slot}';following=f'slot.{slot+1}' if slot<10 else 'packet'
            nodes[name]=dict(transitions=[dict(automatic=True,when=dict(path=own+['mask'],op='mask',value=1<<slot),effects=[dict(op='set',path=items+['target'],value=slot),dict(op='add',path=items+['requested'],value=1)],to=name+'.wait'),dict(automatic=True,to=following)])
            nodes[name+'.wait']=dict(transitions=[dict(automatic=True,when=dict(path=items+['completed'],value_path=items+['requested']),to=following)])
        nodes['packet']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['effect_id'],value=struct.unpack_from('<H',record,14)[0])],to='rejected')])
        nodes['rejected']=dict(transitions=[dict(automatic=True,when=dict(path=items+['result_mask'],op='mask',value=0x8000),effects=[dict(op='set',path=own+['effect_id'],value=0xc2)],to='consume'),dict(automatic=True,to='consume')])
        nodes['consume']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=own+['stage'],value='consuming'),dict(op='add',path=items+['consume_requested'],value=1)],to='consumed')])
        nodes['consumed']=dict(transitions=[dict(automatic=True,when=dict(path=items+['consume_completed'],value_path=items+['consume_requested']),to='apply')])
        nodes['apply']=dict(transitions=[dict(automatic=True,when=dict(path=items+['consume_failed'],value=True),effects=[dict(op='set',path=own+['failed'],value=True),dict(op='set',path=own+['stage'],value='inventory_changed')],end='inventory_changed'),dict(automatic=True,effects=[dict(op='set',path=own+['stage'],value='applying'),dict(op='set',path=['battle','heal_base_stats'],value=True),dict(op='add',path=['battle','damage_request'],value=1)],to='applied')])
        nodes['applied']=dict(transitions=[dict(automatic=True,when=dict(path=['battle','damage_completed'],value_path=['battle','damage_request']),effects=[dict(op='set',path=['battle','heal_base_stats'],value=False),dict(op='set',path=own+['stage'],value='ready')],end='complete')])
        idle=[dict(path=['battle','damage_completed'],value_path=['battle','damage_request']),dict(path=items+['requested'],value_path=items+['completed']),dict(path=items+['consume_requested'],value_path=items+['consume_completed'])]
        when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['completed']),dict(path=items+['item'],value=item_id)]+idle+([dict(path=items+['attacker'],value=attacker),dict(path=items+['modifier_target'],value=modifier_target)] if timed else [])}
        catalog.append(dict(id=f'battle.item.transaction.{item_id}'+(f'.{attacker}.{modifier_target}' if timed else ''),auto_start=True,repeatable=True,journal_transitions=False,entry='stock',when=when,
            enter=[dict(op='copy',path=own+['running'],value_path=own+['requested']),dict(op='set',path=own+['failed'],value=False)],on_end=[dict(op='copy',path=own+['completed'],value_path=own+['running'])],nodes=nodes))
        state=dict(requested=0,completed=0,item=0,target=-1,attacker=-1,modifier_target=-1,result_mask=0,message=0,revive_hp=0,batch=dict(requested=0,running=0,completed=0,mask=0,failed=False,stage='idle',effect_id=0))
        return dict(catalog=catalog,initial_world=dict(battle=dict(items=state)))

    @staticmethod
    def item_effect(record,target,item_id,*,attacker=None,modifier_target=None):
        """Compile retail recovery/cure/revival and timed buffs, 80098d2c.

        This is one target's calculation, before resource application or item
        consumption. The caller owns the target batch, packet initialization,
        base-resource override, inventory transaction and presentation. Mutable
        technique target modes have one battle-local table shared with Chi.
        Timed buffs require the source caster and calculation-context target.
        Unsupported special descriptors fail installation rather than becoming
        no-effect items.
        """
        import hashlib
        import struct
        if len(record)!=16 or not 0<=target<11 or not 1<=item_id<48:raise ValueError('Invalid battle consumable record or target.')
        flags=struct.unpack_from('<H',record,10)[0];factor=record[8];mask=struct.unpack_from('<H',record,12)[0]
        if not flags or (not flags&0xc000 and flags&~0x3f38):raise ValueError('Unconverted special battle consumable effect.')
        if not flags&0xc000 and flags&8 and factor not in range(6):raise ValueError('Unverified consumable status-bank selector.')
        timed=not flags&0xc000 and bool(flags&0xe00)
        if modifier_target is None:modifier_target=target
        if timed and (not isinstance(attacker,int) or not 0<=attacker<11 or not isinstance(modifier_target,int) or not 0<=modifier_target<11):raise ValueError('Timed consumables require source caster and context target slots.')
        own=['battle','items'];actor=['battle_slots',str(target)];damage=['battle','damage',str(target)];nodes={}
        if flags&0xc000:
            following='mp' if flags&0x4000 else 'done'
            if flags&0x8000:
                nodes['start']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=damage+['type'],value=2),dict(op='set',path=damage+['amount'],value=factor*50)],to='hp.boost')])
                nodes['hp.boost']=dict(transitions=[dict(automatic=True,when=dict(path=actor+['status86'],op='mask',value=0x80),effects=[dict(op='math',path=damage+['amount'],operator='mul',value=2,bits=32,signed=False)],to='hp.convert'),dict(automatic=True,to='hp.convert')])
                nodes['hp.convert']=dict(transitions=[dict(automatic=True,when=dict(path=actor+['status36'],op='mask',value=0x8000),effects=[dict(op='set',path=damage+['type'],value=0)],to=following),dict(automatic=True,to=following)])
            else:nodes['start']=dict(transitions=[dict(automatic=True,to='mp')])
            if flags&0x4000:nodes['mp']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=damage+['type'],value=3),dict(op='set',path=damage+['amount'],value=factor*10)],to='done')])
        else:
            nodes['start']=dict(transitions=[dict(automatic=True,when=dict(path=actor+['entity_flags'],op='mask',value=0x80),effects=[dict(op='math',path=own+['result_mask'],operator='bit_or',value=0x8000,bits=16,signed=False),dict(op='set',path=own+['message'],value=0x30)],end='complete'),dict(automatic=True,to='cure')])
            effects=[]
            if flags&0x2000:effects.append(dict(op='math',path=actor+['status7c'],operator='bit_and',value=0x8000,bits=16,signed=False))
            if flags&0x1000:effects.extend([dict(op='set',path=actor+['status80'],value=0),dict(op='math',path=actor+['commands_enabled'],operator='bit_and',value=0xffdf,bits=16,signed=False)])
            nodes['cure']=dict(transitions=[dict(automatic=True,effects=effects,to='revive.modes' if flags&0x100 else 'done')])
            if flags&0x100:
                nodes['revive.modes']=dict(transitions=[dict(automatic=True,when={'all':[dict(path=actor+['command_loadout'],value=2),dict(path=actor+['status88'],op='mask',value=0x400)]},effects=[dict(op='set',path=['battle','ability_targets',str(target),str(index)],value=0x2000) for index in (22,24,25,26,27,28,29,30,31,32)],to='revive'),dict(automatic=True,to='revive')])
                nodes['revive']=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=actor+[name],value=0) for name in ('status7c','status80','status84','status88','status8c')]+[
                    dict(op='copy',path=own+['revive_hp'],value_path=actor+['max_hp']),dict(op='math',path=own+['revive_hp'],operator='mul',value=factor,bits=32,signed=True),dict(op='math',path=own+['revive_hp'],operator='div',value=10,bits=32,signed=True),dict(op='copy',path=actor+['hp'],value_path=own+['revive_hp'],bits=16,signed=False),dict(op='math',path=own+['result_mask'],operator='set_bit',value=target,bits=16,signed=False),
                ],to='done')])
            if timed:
                # Compose the owning duration graph directly into this serial
                # calculation; no runtime Item interpreter or duplicate rule.
                for label in ('cure','revive'):
                    if label in nodes:
                        for edge in nodes[label]['transitions']:
                            if edge.get('to')=='done':edge['to']='buff.5'
                for order,(group,flag,status) in enumerate(((5,0x800,'status84'),(7,0x400,'status88'),(9,0x200,'status8c'))):
                    prefix=f'buff.{group}';following=f'buff.{(7,9)[order]}' if order<2 else 'done'
                    if not flags&flag:
                        nodes[prefix]=dict(transitions=[dict(automatic=True,to=following)]);continue
                    nodes[prefix]=dict(transitions=[dict(automatic=True,effects=[dict(op='math',path=actor+[status],operator='bit_or',value=mask,bits=16,signed=False)],to=prefix+'.high' if group==9 else prefix+'.duration.start')])
                    if group==9:
                        for family,label,next_family in ((0xf000,'high',prefix+'.mid'),(0xf00,'mid',following)):
                            eligible={'not':dict(path=actor+['status8e'],op='mask',value=family)}
                            effects=[dict(op='math',path=actor+[status],operator='bit_and',value=65535^family,bits=16,signed=False),dict(op='math',path=actor+[status],operator='bit_or',value=mask,bits=16,signed=False)]
                            nodes[prefix+'.'+label]=dict(transitions=([dict(automatic=True,when=eligible,effects=effects,to=prefix+'.'+label+'.duration.start')] if mask&family else [])+[dict(automatic=True,to=next_family)])
                    for suffix,next_node in ((('high',prefix+'.mid'),('mid',following)) if group==9 else (('',following),)):
                        duration_prefix=prefix+('.'+suffix if suffix else '')+'.duration.'
                        variant=BattleRulesCompiler.status_duration(attacker,target,group,mask,5,modifier_target=modifier_target,state_path=own+['duration'])
                        message={5:{0x8000:14,0x4000:15,0x2000:16,0x1000:17,0x800:18,0x1800:19},7:{0x8000:21,0x4000:22,0x1000:24,2:25,8:25,1:26,4:26},9:{0x8000:27,0x4000:28,0x2000:29,0x1000:30,0x400:31,0x800:32,0x100:33,0x200:34}}[group].get(mask)
                        for key,node in variant['nodes'].items():
                            for edge in node['transitions']:
                                if 'to' in edge:edge['to']=duration_prefix+edge['to']
                                if 'end' in edge:
                                    del edge['end'];edge['to']=next_node
                                    if message is not None:edge.setdefault('effects',[]).append(dict(op='set',path=own+['message'],value=message))
                            nodes[duration_prefix+key]=node
        if not flags&0xc000 and flags&0x38:
            # Source 80099130..8009920c applies these after timed buffs.
            for node in nodes.values():
                for edge in node['transitions']:
                    if edge.get('to')=='done':edge['to']='protection'
            effects=[]
            if flags&0x20:effects.append(dict(op='math',path=actor+['status7e'],operator='bit_or',value=0x3f7c,bits=16,signed=False))
            if flags&0x10:effects.append(dict(op='math',path=actor+['status7e'],operator='bit_or',value=0xfffe,bits=16,signed=False))
            if flags&8:
                effects.append(dict(op='set',path=actor+[f'status{0x84+factor*2:x}'],value=0))
                if factor in (0,2,4):effects.append(dict(op='set',path=own+['message'],value=0x35+factor//2))
            nodes['protection']=dict(transitions=[dict(automatic=True,effects=effects,to='done')])
        nodes['done']=dict(transitions=[dict(automatic=True,end='complete')])
        return dict(id=f'battle.item.effect.{item_id}.{target}'+(f'.{attacker}.{modifier_target}' if timed else ''),auto_start=True,repeatable=True,journal_transitions=False,
            when={'all':[dict(path=own+['requested'],op='gt',value_path=own+['completed']),dict(path=own+['item'],value=item_id),dict(path=own+['target'],value=target)]+([dict(path=own+['attacker'],value=attacker),dict(path=own+['modifier_target'],value=modifier_target)] if timed else [])},entry='start',
            enter=[dict(op='set',path=own+['duration'],value=dict(value=0,tiers=0))] if timed else [],
            on_end=[dict(op='copy',path=own+['completed'],value_path=own+['requested'])],nodes=nodes,
            source=dict(handler=0x80098d2c,record_sha256=hashlib.sha256(record).hexdigest(),flags=flags))

    @staticmethod
    def drain(attack,attacker,target,attack_id):
        """Compile the retail US result-kind3 handler (80095d4c..80096014).

        The original source handler is not implemented by Noah. It consumes
        one full 15-bit RNG roll, checks inclusive accuracy, then drains a
        percentage of the selected maximum stat (or leaves target HP at one).
        Damage application is a separately scheduled native transaction.
        """
        if len(attack)!=40 or attack[0x16]!=3 or not 0<=attacker<11 or not 0<=target<11:
            raise ValueError('Invalid drain record or battle slot.')
        chance_mode,mode=attack[0x18],attack[0x1a]
        if chance_mode not in (0,1) or mode not in (0,1,2,3,5):
            raise ValueError('Unverified drain accuracy/stat selector.')
        own=['battle'];source=['battle_slots',str(attacker)];recipient=['battle_slots',str(target)]
        roll=own+['roll'];quotient=own+['quotient'];amount=own+['drain_amount']
        def effect(op,path,**args):return dict(op=op,path=path,**args)
        def math(path,operator,value=None,value_path=None):
            return effect('math',path,operator=operator,bits=32,signed=False,**(dict(value_path=value_path) if value_path is not None else dict(value=value)))
        def edge(to=None,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects))
            if when is not None:result['when']=when
            if to is None:result['end']='complete'
            else:result['to']=to
            return result
        reset=[effect('set',own+['damage',str(slot)],value=dict(type=-1,amount=0)) for slot in range(11)]
        random=[effect('random',roll,maximum=32767,seed_path=['random_seed']),effect('copy',quotient,value_path=roll),math(quotient,'div',100),math(quotient,'mul',100),math(roll,'sub',value_path=quotient)]
        accuracy=dict(path=roll,op='lte',**(dict(value=attack[0x1c]) if chance_mode else dict(value_path=source+['special_accuracy'])))
        failure=[effect('set',own+['damage',str(target),'type'],value=6)]
        nodes={'start':dict(transitions=[edge('chance',effects=reset+random)]),
               'chance':dict(transitions=[edge('immunity' if mode in (2,3) else 'amount',accuracy),edge(effects=failure)])}
        if mode in (2,3):
            nodes['immunity']=dict(transitions=[edge(when={'any':[dict(path=recipient+[flag],op='mask',value=0x200) for flag in ('status88','status8a')]},effects=failure),edge('amount')])
        if mode==5:
            calculate=[effect('copy',amount,value_path=recipient+['hp']),math(amount,'sub',1)]
        else:
            stat_owner=source if mode in (0,2) else recipient
            calculate=[effect('copy',amount,value_path=stat_owner+['max_ep' if mode in (2,3) else 'max_hp']),math(amount,'mul',attack[0x11]),math(amount,'div',20)]
        calculate.append(math(amount,'bit_and',65535))
        for slot,result in ((attacker,3 if mode in (2,3) else 2),(target,1 if mode in (2,3) else 0)):
            calculate += [effect('set',own+['damage',str(slot),'type'],value=result),effect('copy',own+['damage',str(slot),'amount'],value_path=amount)]
        nodes['amount']=dict(transitions=[edge(effects=calculate)])
        return dict(id=f'battle.rules.drain.{attacker}.{target}.{attack_id}',auto_start=True,repeatable=True,journal_transitions=False,entry='start',
                    when={'all':[dict(path=own+['attack_request'],op='gt',value_path=own+['attack_completed']),dict(path=own+['attack_actor'],value=attacker),dict(path=own+['attack_target'],value=target),dict(path=own+['attack_id'],value=attack_id)]},
                    on_end=[effect('copy',own+['attack_completed'],value_path=own+['attack_request']),effect('add',own+['damage_request'],value=1)],nodes=nodes,
                    source=dict(handler=0x80095d4c,result_kind=3,accuracy_mode=chance_mode,stat_selector=mode))

    @staticmethod
    def physical(attack,attacker,target,attack_id):
        """Compile ordinary on-foot physical damage (US 80094ee4).

        Basic records use physical offence/defence, no weapon-component selector
        or explicit element/break payload. Live stat/status modifiers and weapon
        elements are retained. Alternate class/weapon/ether handlers are separate
        conversions; this is the calculation stage before post-hit reactions.
        """
        import struct
        if len(attack)!=40 or attack[0x16]!=0 or not 0<=attacker<11 or not 0<=target<11:
            raise ValueError('Invalid physical record or battle slot.')
        flags=struct.unpack_from('<H',attack,10)[0]
        if flags&~0x800 or any(attack[i] for i in (0x10,0x1a,0x1b,0x22)):
            raise ValueError('Physical record requires another weapon, element or damage handler.')
        own=['battle'];a=['battle_slots',str(attacker)];t=['battle_slots',str(target)];p=own+['physical'];nodes={};steps=[]
        def set_(path,value):return dict(op='set',path=path,value=value)
        def cp(path,source,**kwargs):return dict(op='copy',path=path,value_path=source,**kwargs)
        def m(path,operator,value=None,value_path=None,bits=32,signed=True):
            return dict(op='math',path=path,operator=operator,bits=bits,signed=signed,**(dict(value_path=value_path) if value_path is not None else dict(value=value)))
        def edge(to=None,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects))
            if when is not None:result['when']=when
            if to is None:result['end']='complete'
            else:result['to']=to
            return result
        def test(path,value,op='eq'):return dict(path=path,value=value,op=op)
        def bit(path,value):return test(path,value,'mask')
        def step(name,effects,when=None):steps.append((name,list(effects),when))
        def modulo(path,denominator=None,denominator_path=None):
            operand=dict(value_path=denominator_path) if denominator_path is not None else dict(value=denominator)
            q=p+['quotient']
            return [cp(q,path),m(q,'div',**operand),m(q,'mul',**operand),m(path,'sub',value_path=q)]
        def roll(denominator=100,denominator_path=None):
            path=p+['roll']
            return [dict(op='random',path=path,maximum=32767,seed_path=['random_seed'])]+modulo(path,denominator,denominator_path)
        hit=p+['hit'];off=p+['offence'];defence=p+['defence'];amount=p+['amount'];temp=p+['temp']
        reset=[set_(own+['damage',str(i)],dict(type=-1,amount=0)) for i in range(11)]+[set_(p,{})]
        for who,path in (('a',a),('t',t)):
            for label,first,second in (('accuracy','status84','status86'),('power','status88','status8a'),('element','status8c','status8e')):
                reset += [cp(p+[who+'.'+label],path+[first]),m(p+[who+'.'+label],'bit_or',value_path=path+[second])]
        nodes['start']=dict(transitions=[edge('immune',effects=reset)])
        nodes['immune']=dict(transitions=[edge(when=bit(t+['status34'],0x8000),effects=[set_(own+['damage',str(target),'type'],0)]),edge('hit.fast')])
        nodes['hit.fast']=dict(transitions=[edge('offence',bit(p+['t.accuracy'],0x100),[set_(hit,3)]),edge('offence',{'any':[bit(t+['status7c'],0x2000),bit(t+['status80'],0x1000)]},[set_(hit,1)]),edge('hit.init')])
        nodes['hit.init']=dict(transitions=[edge('hit.blind',effects=[set_(p+['hit_modifier'],0),set_(p+['avoid_modifier'],0),cp(p+['hit_difference'],a+['hit']),m(p+['hit_difference'],'add',struct.unpack_from('<b',attack,0x15)[0]),m(p+['hit_difference'],'sub',value_path=t+['evade'])])])
        for name,path,mask,effects,following in (
            ('hit.blind',a+['status7c'],0x400,[m(p+['hit_modifier'],'sub',50)],'hit.boost'),
            ('hit.boost',p+['a.accuracy'],0x1000,[m(p+['hit_modifier'],'add',30)],'hit.avoid'),
            ('hit.avoid',p+['t.accuracy'],0x800,[set_(p+['avoid_modifier'],50)],'hit.draw'),
        ):
            nodes[name]=dict(transitions=[edge(following,bit(path,mask),effects),edge(following)])
        nodes['hit.draw']=dict(transitions=[edge('hit.guard',effects=roll()+[cp(p+['delta'],p+['roll']),m(p+['delta'],'sub',value_path=p+['hit_difference'],bits=16)])])
        nodes['hit.guard']=dict(transitions=[edge('hit.guard.result',bit(t+['entity_flags'],1)),edge('hit.single.evade')])
        nodes['hit.guard.result']=dict(transitions=[edge('offence',test(p+['roll'],94,'gt'),[set_(hit,1)]),edge('offence',effects=[set_(hit,2)])])
        for name,mask,failure,following in (('hit.single.evade',0x20,3,'hit.single.guard'),('hit.single.guard',0x40,2,'hit.normal')):
            nodes[name]=dict(transitions=[edge(name+'.result',bit(p+['t.accuracy'],mask)),edge(following)])
            nodes[name+'.result']=dict(transitions=[edge('offence',test(p+['delta'],50,'lt'),[set_(hit,1)]),edge('offence',effects=[set_(hit,failure)])])
        nodes['hit.normal']=dict(transitions=[edge('hit.normal.check',effects=[cp(p+['threshold'],p+['hit_modifier']),m(p+['threshold'],'sub',value_path=p+['avoid_modifier']),m(p+['threshold'],'add',90,bits=16)])])
        nodes['hit.normal.check']=dict(transitions=[edge('hit.second',dict(path=p+['delta'],op='lt',value_path=p+['threshold'])),edge('offence',effects=[set_(hit,3)])])
        nodes['hit.second']=dict(transitions=[edge('hit.second.check',effects=roll()+[cp(p+['delta'],p+['roll']),m(p+['delta'],'sub',value_path=p+['hit_difference'],bits=16),m(p+['threshold'],'sub',5,bits=16)])])
        nodes['hit.second.check']=dict(transitions=[edge('offence',dict(path=p+['delta'],op='gte',value_path=p+['threshold']),[set_(hit,2)]),edge('offence',effects=[set_(hit,1)])])
        step('offence',[set_(p+['factor'],4)])
        step('offence.boost',[m(p+['factor'],'add',1)],bit(p+['a.accuracy'],0x2000))
        step('offence.penalty',[m(p+['factor'],'sub',1)],bit(a+['status7c'],0x200))
        step('offence.desperate',[cp(temp,a+['max_hp']),m(temp,'div',10),cp(p+['hp_ratio'],a+['hp']),m(p+['hp_ratio'],'div',value_path=temp),m(p+['factor'],'add',10),m(p+['factor'],'sub',value_path=p+['hp_ratio'])],bit(p+['a.accuracy'],0x400))
        step('offence.base',[m(p+['factor'],'bit_and',255),cp(off,a+['attack']),m(off,'mul',value_path=p+['factor']),m(off,'div',4,bits=16,signed=False)])
        if attacker<3:step('offence.class',[cp(temp,off),m(temp,'div',5),m(off,'add',value_path=temp,bits=16,signed=False)],test(a+['command_loadout'],10))
        step('defence.base',[cp(defence,t+['defence'])])
        step('defence.boost',[m(defence,'mul',3),m(defence,'div',2)],bit(p+['t.accuracy'],0x100))
        step('defence.armour',[m(defence,'add',value_path=t+['armour'],bits=16,signed=False),set_(p+['party_dead'],0)])
        for i in range(3):step(f'defence.dead.{i}',[m(p+['party_dead'],'add',1)],bit(['battle_slots',str(i),'status7c'],0x8000))
        dead=dict(path=p+['party_dead'],op='gt',value=0)
        step('defence.trait4',[set_(temp,4),m(temp,'sub',value_path=p+['party_dead']),m(defence,'mul',value_path=temp),m(defence,'div',4,bits=16,signed=False)],{'all':[dead,bit(t+['status32'],4)]})
        for flag in (2,1):
            step(f'defence.trait{flag}',[cp(temp,p+['party_dead']),m(temp,'add',2),m(defence,'mul',value_path=temp),m(defence,'div',2,bits=16,signed=False)],{'all':[dead,bit(t+['status32'],flag)]})
        for name,value,path in (('attack',off,p+['a.power']),('defence',defence,p+['t.power'])):
            for mask,operator,divisor in ((8 if name=='attack' else 4,'add',5),(2 if name=='attack' else 1,'add',10),(4 if name=='attack' else 8,'sub',5),(1 if name=='attack' else 2,'sub',10)):
                step(f'{name}.buff.{mask}',[cp(temp,value),m(temp,'div',divisor),m(value,operator,value_path=temp,bits=16,signed=False)],bit(path,mask))
        step('defence.break',[cp(temp,defence),m(temp,'div',4),m(defence,'sub',value_path=temp,bits=16,signed=False),m(t+['status80'],'bit_and',0xffbf,bits=16,signed=False)],bit(t+['status80'],0x40))
        step('offence.break',[cp(temp,off),m(temp,'div',4),m(off,'sub',value_path=temp,bits=16,signed=False),m(a+['status80'],'bit_and',0xff7f,bits=16,signed=False)],bit(a+['status80'],0x80))
        # A basic record has no explicit element; an equipped element comes
        # from the live weapon flags. Preserve weakness/resistance ordering.
        element=p+['element'];resistance=p+['resistance'];factor=p+['element_factor']
        step('element.init',[cp(element,p+['a.element']),m(element,'shift_right',12),cp(resistance,p+['t.element']),m(resistance,'shift_right',8),m(resistance,'bit_and',15),cp(temp,t+['status38']),m(temp,'bit_and',value_path=element),m(temp,'bit_and',63),set_(factor,10)])
        step('element.weak',[set_(factor,15)],test(temp,0,'ne'))
        step('element.weak.extra',[set_(factor,18)],{'all':[test(temp,0,'ne'),bit(t+['status38'],0x40)]})
        step('element.weak.weapon',[m(factor,'add',2)],test(temp,0,'ne'))
        step('element.match',[cp(temp,resistance),m(temp,'bit_and',value_path=element)])
        match={'all':[test(temp,0,'ne'),bit(p+['t.element'],2)]}
        step('element.resist',[m(factor,'sub',3)],match)
        step('element.resist.extra',[m(factor,'sub',3)],{'all':[match,bit(p+['t.element'],4)]})
        step('element.absorb',[set_(hit,4)],{'all':[match,bit(p+['t.element'],8)]})
        for el,opposite in ((2,1),(1,2),(4,8),(8,4)):
            step(f'element.opposite.{el}',[m(factor,'add',3)],{'all':[test(element,el),bit(resistance,opposite)]})
        step('element.minimum',[set_(factor,1)],test(factor,1,'lt'))
        step('element.apply',[m(off,'mul',value_path=factor),m(off,'div',10,bits=16,signed=False)])
        for label,value,path in (('offence',off,a),('defence',defence,t)):
            step(label+'.trait16',[cp(temp,value),m(temp,'div',5),m(value,'add',value_path=temp,bits=16,signed=False)],bit(path+['status32'],16))
        step('damage.base',[cp(amount,off),m(amount,'mul',4),cp(temp,defence),m(temp,'mul',3),m(amount,'sub',value_path=temp),m(amount,'mul',attack[0x11]),m(amount,'div',20)])
        for index,(name,effects,condition) in enumerate(steps):
            following=steps[index+1][0] if index+1<len(steps) else 'variance'
            nodes[name]=dict(transitions=[edge(following,condition,effects)]+([edge(following)] if condition is not None else []))
        nodes['variance']=dict(transitions=[edge('result',test(amount,1,'lt'),[set_(amount,0)]),edge('variance.small',test(amount,10,'lt')),edge('variance.large')])
        nodes['variance.small']=dict(transitions=[edge('result',effects=roll(2)+[m(amount,'add',value_path=p+['roll'])])])
        nodes['variance.large']=dict(transitions=[edge('result',effects=[cp(p+['spread'],amount),m(p+['spread'],'div',10),m(p+['spread'],'add',2)]+roll(denominator_path=p+['spread'])+[m(amount,'add',value_path=p+['roll'])])])
        result=own+['damage',str(target)]
        nodes['result']=dict(transitions=[edge('result.full',test(hit,1)),edge('result.cap',test(hit,2),[m(amount,'div',2),set_(result+['type'],5)]),edge('result.cap',test(hit,3),[set_(amount,0),set_(result+['type'],4)]),edge('result.cap',test(hit,4),[set_(result+['type'],2)])])
        nodes['result.full']=dict(transitions=[edge('result.cap',test(amount,1,'lt'),[set_(amount,1),set_(result+['type'],0)]),edge('result.cap',effects=[set_(result+['type'],0)])])
        nodes['result.cap']=dict(transitions=[edge(effects=[cp(result+['amount'],amount)],when=test(amount,9999,'lte')),edge(effects=[set_(result+['amount'],9999)])])
        return dict(id=f'battle.rules.physical.{attacker}.{target}.{attack_id}',auto_start=True,repeatable=True,journal_transitions=False,entry='start',
                    when={'all':[dict(path=own+['attack_request'],op='gt',value_path=own+['attack_completed']),test(own+['attack_actor'],attacker),test(own+['attack_target'],target),test(own+['attack_id'],attack_id),test(a+['mounted'],False),test(t+['mounted'],False),test(a+['command_loadout'],4,'ne'),test(a+['command_loadout'],7,'ne')]},
                    on_end=[cp(own+['attack_completed'],own+['attack_request']),dict(op='add',path=own+['damage_request'],value=1)],nodes=nodes,
                    source=dict(handler=0x80094ee4,result_kind=0,stage='calculation',on_foot=True,unsupported_command_loadouts=[4,7]))

    @staticmethod
    def post_attack(attack,attacker,target,attack_id):
        """Native on-foot post-result reactions, retail US 800946f4.

        Counterattack selection and enemy counter/death scripts are separate
        stages. Explicit ether-result conversions require their own handler.
        """
        import struct
        if len(attack)!=40 or struct.unpack_from('<H',attack,10)[0]&0x100 or not 0<=attacker<11 or not 0<=target<11:
            raise ValueError('Unverified post-attack record or participant.')
        own=['battle'];a=['battle_slots',str(attacker)];t=['battle_slots',str(target)];r=own+['damage',str(target)];scratch=own+['post'];nodes={};steps=[]
        def st(path,value):return dict(op='set',path=path,value=value)
        def cp(path,source):return dict(op='copy',path=path,value_path=source)
        def m(path,operator,value=None,value_path=None,bits=32):return dict(op='math',path=path,operator=operator,bits=bits,signed=False,**(dict(value_path=value_path) if value_path is not None else dict(value=value)))
        def edge(to=None,when=None,effects=()):
            result=dict(automatic=True,effects=list(effects))
            if when is not None:result['when']=when
            if to is None:result['end']='complete'
            else:result['to']=to
            return result
        def test(path,value,op='eq'):return dict(path=path,value=value,op=op)
        def bit(path,mask):return test(path,mask,'mask')
        def step(name,effects,when=None):steps.append((name,list(effects),when))
        def roll():
            path=scratch+['roll'];q=scratch+['quotient']
            return [dict(op='random',path=path,maximum=32767,seed_path=['random_seed']),cp(q,path),m(q,'div',100),m(q,'mul',100),m(path,'sub',value_path=q)]
        nodes['start']=dict(transitions=[edge('damage',test(r+['type'],0),[st(scratch,{})]),edge('polarity')])
        step('damage',[])
        if attacker<3:
            step('tracker',[cp(scratch+['tracker'],a+['kill_tracker']),m(scratch+['tracker'],'add',1,bits=16)],dict(path=r+['amount'],value_path=t+['hp']))
            step('tracker.store',[cp(a+['kill_tracker'],scratch+['tracker'])],{'all':[dict(path=r+['amount'],value_path=t+['hp']),test(scratch+['tracker'],65000,'lte')]})
        step('wake',[m(t+['status80'],'bit_and',0xefff,bits=16)])
        # These conditional rolls are emitted as graph branches to retain the
        # original draw count. They are not per-frame presentation randomness.
        step('status.roll',roll(),bit(t+['status80'],0x2000))
        step('status.clear',[m(t+['status80'],'bit_and',0xdfff,bits=16)],{'all':[bit(t+['status80'],0x2000),test(scratch+['roll'],70,'lt')]})
        step('trait.roll',roll()+[st(scratch+['threshold'],60)],bit(t+['status32'],0x80))
        step('trait.threshold',[st(scratch+['threshold'],80)],{'all':[bit(t+['status32'],0x80),test(t+['command_loadout'],0)]})
        step('trait.half',[cp(scratch+['half'],r+['amount']),m(scratch+['half'],'div',2)],bit(t+['status32'],0x80))
        nodes['trait.adjust']=dict(transitions=[edge('reflection',{'all':[bit(t+['status32'],0x80),dict(path=scratch+['roll'],op='lt',value_path=scratch+['threshold'])]},[cp(r+['amount'],scratch+['half'])]),edge('reflection',bit(t+['status32'],0x80),[m(r+['amount'],'add',value_path=scratch+['half'])]),edge('reflection')])
        # Link the sequential portion into the conditional trait adjustment.
        for i,(name,effects,condition) in enumerate(steps):
            following=steps[i+1][0] if i+1<len(steps) else 'trait.adjust'
            nodes[name]=dict(transitions=[edge(following,condition,effects)]+([edge(following)] if condition is not None else []))
        steps=[]
        step('reflection',[st(own+['damage',str(attacker),'type'],0),cp(own+['damage',str(attacker),'amount'],r+['amount'])],bit(t+['status32'],0x20))
        if attacker<3 and attacker!=target:
            step('commands.restore',[m(t+['status7c'],'bit_and',0xfffd,bits=16),cp(t+['commands_enabled'],t+['commands_default'])],bit(t+['status7c'],2))
        step('formation.status',[m(['battle_slots',str(i),'status80'],'bit_and',0xffdf,bits=16) for i in range(3,11)],{'all':[test(t+['command_loadout'],3),dict(path=t+['hp'],op='lte',value_path=r+['amount'])]})
        for i,(name,effects,condition) in enumerate(steps):
            following=steps[i+1][0] if i+1<len(steps) else 'polarity'
            nodes[name]=dict(transitions=[edge(following,condition,effects)]+([edge(following)] if condition is not None else []))
        nodes['polarity']=dict(transitions=[edge('healing.multiplier',{'all':[bit(t+['status36'],0x8000),test(r+['type'],2)]},[st(r+['type'],0)]),edge('healing.multiplier',{'all':[bit(t+['status36'],0x8000),{'any':[test(r+['type'],0),test(r+['type'],5)]}]},[st(r+['type'],2)]),edge('healing.multiplier')])
        nodes['healing.multiplier']=dict(transitions=[edge('ep.immunity',{'all':[bit(t+['status86'],0x80),test(r+['type'],2)]},[m(r+['amount'],'mul',2)]),edge('ep.immunity')])
        nodes['ep.immunity']=dict(transitions=[edge(when={'all':[bit(t+['status8a'],0x200),test(r+['type'],1)]},effects=[st(r+['amount'],0)]),edge()])
        return dict(id=f'battle.rules.post.{attacker}.{target}.{attack_id}',auto_start=True,repeatable=True,journal_transitions=False,entry='start',nodes=nodes,
                    when={'all':[dict(path=own+['calculation_completed'],op='gt',value_path=own+['attack_completed']),test(own+['attack_actor'],attacker),test(own+['attack_target'],target),test(own+['attack_id'],attack_id)]},
                    on_end=[cp(own+['attack_completed'],own+['calculation_completed']),dict(op='add',path=own+['damage_request'],value=1)],source=dict(handler=0x800946f4,on_foot=True))
