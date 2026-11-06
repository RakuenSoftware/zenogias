"""Run original on-foot drawings through native WoL rules and rendering.

Default cases isolate clips. --prepared exercises ordered damage results;
--choreography adds original approach/return routes; --commit exercises native
AP ownership, and --controls enters through keyboard/controller input events.
These checks do not stand in for campaign encounter/menu integration.
"""
import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.battle_cinematic import BattleCinematicCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1]
    with tempfile.TemporaryDirectory(prefix='xeno-basic-attacks-') as temporary,XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        party_lethal='--party-lethal' in sys.argv;lethal='--lethal' in sys.argv;names='--names' in sys.argv;menu='--menu' in sys.argv;controls='--controls' in sys.argv
        if menu:assert controls,'--menu requires --controls.'
        cancel='--cancel' in sys.argv
        if cancel:assert '--controls' in sys.argv and '--commit' in sys.argv,'--cancel requires --controls --commit.'
        commit='--commit' in sys.argv;prepared='--prepared' in sys.argv;choreography='--choreography' in sys.argv;clips={};movements={}
        defend_cases=[];party_death='--party-death' in sys.argv;death_mode='--death' in sys.argv or party_death;death_clips={};party_deaths={}
        movement_mode='--movement' in sys.argv;enemy_alt='--enemy-alt' in sys.argv;enemy_mode='--enemy' in sys.argv or enemy_alt
        if death_mode:assert (enemy_mode or party_death) and not prepared and not movement_mode and not choreography,'--death requires a standalone enemy fixture.'
        folder=Path(temporary);arena=BattleAssetImporter(disc,15,3 if enemy_mode and not enemy_alt else 0);document=arena.export(folder)
        effects=BattleEffectCompiler(disc,{str(slot):(dict(extent_path=['battle_frames',str(slot),'frame_extent'],source_scale_path=['battle_slots',str(slot),'source_scale']) if '--live-extents' in sys.argv else dict(height=2)) for slot in (0,1,3)},clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        assets=arena.install_enemy_sprites(folder,(0,1),effects=effects);assets.update(arena.install_party_sprites(folder,[0,2],(0,1,21) if party_death or prepared and enemy_mode else (0,1),effects=effects,battle_attack_voice_enabled=(True if '--voices' in sys.argv else False) if enemy_mode or party_death else None));assets.update(arena.install_interface(folder,include_names=names))
        reactions={} if movement_mode or death_mode else {(str(actor),animation):effects.on_foot_action(bank,actor,origin,animation,0,reaction=True) for bank,actor,origin in ([('party.base.0',0,3),('party.base.2',1,3)] if enemy_mode else [('enemy.1.1',3,0)]) for animation in ((10,12,15) if enemy_mode else (8,9,10,12))}
        if not movement_mode and not death_mode:
            # A normal encounter library contains travel poses alongside its
            # attack/reaction clips; exercise their shared bank definitions.
            for bank,actor,target in [('party.base.0',0,3),('party.base.2',1,3),(f'enemy.1.{arena.configuration[8]&127}',3,0)]+([(f'enemy.1.{arena.configuration[8]&127}',3,1)] if choreography else []):
                for animation in ((2,3,4) if choreography else (3,4)):
                    clip=effects.on_foot_action(bank,actor,target,animation,0,movement=True,destination_path=['battle','movement_goal'])
                    if (actor==3)==enemy_mode:movements[(actor,target,animation)]=clip
        if party_death or prepared and enemy_mode:
            party_deaths={slot:assets['character.'+name]['source']['death'] for slot,name in ((0,'battle-fei'),(1,'battle-citan'))}
        cases=[];actions={'battle.enter':dict(effects=[]),'battle.tick':dict(effects=[dict(op='copy',path=['presentation','actor_tick'],scope='facts',value_path=['actor_tick'])])}
        for character,actor,target in ([('party.base.0',0,3),('party.base.2',1,3),(f'enemy.1.{arena.configuration[8]&127}',3,0)] if movement_mode else [(('enemy.1.1' if enemy_alt else 'enemy.1.0'),3,0),(('enemy.1.1' if enemy_alt else 'enemy.1.0'),3,1)] if enemy_mode else [(0,0,3),(2,1,3)]):
            if party_death:
                name=f'test.party_death.{actor}';actions[name]=dict(effects=[])
                cases.append(dict(action=name,root=name,root_path=['battle','deaths','slots',str(actor)],actor=actor,target=target,kind=0,animation=21,death=True,party_death=True))
                continue
            if death_mode and target!=0:continue
            for attack in ((21,) if death_mode else (2,3,4) if movement_mode else (29,31) if enemy_alt else (29,30,31,32) if enemy_mode else range(7)):
                for kind in ((0,) if movement_mode or death_mode else (0,4,5,6) if enemy_alt else (0,4,5)):
                    result=effects.on_foot_action(character,actor,target,attack,kind,reaction=death_mode,**(dict(movement=True,destination_path=['battle','movement_goal']) if movement_mode else dict(destination_path=['battle','movement_goal']) if choreography else {}));name=result['flow']['id']
                    actions[name]=dict(effects=[dict(op='add',path=result['request'],value=1),dict(op='set',path=['battle','attack_actor'],value=actor),dict(op='set',path=['battle','damage',str(target),'amount'],value=15),dict(op='set',path=['battle','damage',str(target),'type'],value=kind)])
                    cases.append(dict(action=name,root=name,actor=actor,target=target,kind=kind,animation=attack,attack_pose=result['actor'],death=death_mode))
                    if death_mode:death_clips[actor]=result
                    if prepared:
                        assert not movement_mode
                        clips[(actor,target,attack,kind)]=result
                    if movement_mode:
                        positions={str(slot):document['party_slots'][slot]['position'] for slot in (0,1)};positions.update({str(item['id']):item['position'] for item in document['enemy_characters']})
                        home=positions[str(actor)];approach=list(positions[str(target)]);approach[0]+=(-1 if home[0]<approach[0] else 1)*1.25
                        start,goal=(home,approach) if attack in (2,3) else (approach,home)
                        cases[-1].update(start=start,goal=goal)
                        actions[name]['effects'].append(dict(op='set',path=['battle','movement_goal'],value=dict(zip(('x','y','z'),goal))))
        if party_lethal:
            assert enemy_mode and prepared and choreography
            cases=[case for case in cases if case['actor']==3 and case['target']==0 and case['animation']==31 and case['kind']==0]
            cases[0]['fallen_party']=0
        if controls:assert commit,'--controls requires --commit.'
        if commit:
            assert prepared and choreography and not enemy_mode and not movement_mode
            selected=[]
            for actor in (0,1):
                for animation,kind,costs in ((0,0,(1,1,1)),(0,4,(1,2)),(4,0,(2,1)),(6,0,(3,))):
                    case=copy.deepcopy(next(case for case in cases if (case['actor'],case['animation'],case['kind'])==(actor,animation,kind)))
                    case.update(commit=True,controls=controls,menu=menu,costs=(1,) if cancel else costs,cancel=cancel);selected.append(case)
                    if cancel:break
            cases=selected
        if lethal:
            assert commit
            cases=[case for case in cases if case['actor']==0 and case['costs']==(3,)]
        if prepared and not enemy_mode:
            death_clips[3]=effects.on_foot_action('enemy.1.1',3,0,21,0,reaction=True)
        if '--voices' in sys.argv and not party_death:
            assert enemy_mode and {'sound/battle.sprite.82','sound/battle.sprite.84'} <= {request[2] for request in effects.audio_requests}
        source_actors=sum(1 for flow in effects.catalog if not flow['id'].endswith('.pool_release'))
        for flow in effects.catalog:
            for node in flow['nodes'].values():
                for edge in node['transitions']:
                    retained=[]
                    for command in edge.get('commands',[]):
                        if command['type']=='sound.play':continue # Separate owned audio-rendering boundary.
                        if command['type']=='actor.animation' and (command['args'].get('actor'),command['args'].get('animation')) in reactions:
                            reaction=reactions[(command['args']['actor'],command['args']['animation'])]
                            edge.setdefault('effects',[]).extend([dict(op='add',path=['battle_effects','_pool','reaction.'+command['args']['actor'],'generation'],value=1),dict(op='add',path=reaction['request'],value=1)])
                        else:retained.append(command)
                    edge['commands']=retained
        effects.link_timelines();assets.update(effects.install(folder))
        assert enemy_mode or movement_mode or party_death or len(effects.actors)<source_actors//4,(len(effects.actors),source_actors)
        for actor in effects.actors:assert 'character.'+actor['effect_asset'] in assets
        document.update(presentation_hz=60,combatants=[],interface='battle.interface'+('.'+str(arena.configuration[0]) if names else ''),effect_actors=effects.actors)
        document['characters']=[dict(id=slot,asset=asset,position=document['party_slots'][slot]['position']) for slot,asset in ((0,'battle-fei'),(1,'battle-citan'))]+document['enemy_characters']
        document['objects'].extend(dict(id=item['id'],model=-1,sprite=True,position=item['position']) for item in document['characters']);document['objects'].extend(effects.actors)
        for filename in document['textures'].values():assets[filename]=dict(file=filename)
        document_path=folder/'arena.json';document_path.write_text(json.dumps(document));assets['battle.15.0']=dict(file=document_path.name)
        displays=BattleRulesCompiler.damage_displays();world=copy.deepcopy(displays['initial_world'])
        world.update(random_seed=0,vars={'0':0},gear_positions={},battle_effects=effects.world,presentation=dict(actor_tick=0,effects_active=0))
        world['battle'].update(target_markers=dict(ready=False),attack_actor=0,damage={str(slot):dict(type=-1,amount=65535) for slot in range(11)})
        world['battle_slots']={str(slot):dict(filled=slot in (0,1,3),source_mirror=False,source_scale=8192) for slot in range(12)}
        world['battle_frames']={str(slot):dict(frame_extent_scale=8192,frame_header_extent=0,frame_extent=0,frame_header_height=0,frame_height=0) for slot in range(12)}
        if '--live-extents' in sys.argv:
            frame_actions=BattleRulesCompiler.from_disc(disc,15,arena.battle,party=(0,2))['actions']
            for key in ('battle.frames','battle.tick'):actions[key]=frame_actions[key]
        program=dict(presentation_hz=60,catalog=effects.catalog+displays['catalog'],world=world,actions=actions,configuration=dict(transition_budget=32768,batch_clock_completions=True,journal_lifecycle=False))
        if death_mode:
            rules=BattleRulesCompiler.from_disc(disc,15,arena.battle,party=(0,2))
            world['battle']['deaths']=copy.deepcopy(rules['initial_world']['battle']['deaths'])
            world['battle']['action_queue']=copy.deepcopy(rules['initial_world']['battle']['action_queue'])
            world['battle_slots']=copy.deepcopy(rules['initial_world']['battle_slots'])
            program['catalog'] += [flow for flow in rules['catalog'] if flow['id']=='battle.deaths']
            for case in cases:
                program['actions'][case['action']]=dict(effects=[dict(op='set',path=['battle_slots',slot,'hp'],value=stats['hp']) for slot,stats in world['battle_slots'].items()]+[dict(op='set',path=['battle_slots',slot,'status7c'],value=0) for slot in world['battle_slots']]+[dict(op='set',path=['random_seed'],value=0),dict(op='set',path=['battle','deaths'],value=copy.deepcopy(world['battle']['deaths'])),dict(op='set',path=['battle_slots',str(case['actor']),'hp'],value=0),dict(op='set',path=['battle_slots',str(case['actor']),'status7c'],value=0x8000)])
            BattleCinematicCompiler.link_on_foot_queue(program,effects,{},deaths=death_clips,party_deaths=party_deaths)
        if prepared:
            # Real rules prepare successive original attack packets; the native
            # source queue and playback linker own it through completion.
            rules=BattleRulesCompiler.from_disc(disc,15,arena.battle,party=(0,2))
            if choreography:
                # Exercise a valid cross-row state so original intermediate
                # waypoints and source formation relocation both run.
                roster=rules['initial_world']['battle_slots'];moving=(3,) if enemy_mode else (0,1)
                old=roster[str(moving[0])]['row'];new=1-old;offset=8 if enemy_mode else 0
                rules['initial_world']['battle_formations'][str(old+offset)]=dict(count=0,member_mask=0)
                rules['initial_world']['battle_formations'][str(new+offset)]=dict(count=len(moving),member_mask=(1<<len(moving))-1)
                for member,slot in enumerate(moving):roster[str(slot)].update(row=new,member=member,home=copy.deepcopy(rules['initial_world']['battle_layout']['positions'][str(new)][member+(3 if enemy_mode else 0)]))
                for item in document['characters']+document['objects']:
                    if item['id'] in moving:item['position']=[roster[str(item['id'])]['home'][axis] for axis in ('x','y','z')]
                document_path.write_text(json.dumps(document))
            world['battle'].update(copy.deepcopy(rules['initial_world']['battle']))
            for key,value in rules['initial_world'].items():
                if key not in ('battle','presentation'):world[key]=copy.deepcopy(value)
            world['battle_effects']=effects.world
            installed_ids={flow['id'] for flow in program['catalog']}
            program['catalog'] += [flow for flow in rules['catalog'] if flow['id'] not in installed_ids]
            for key,value in rules['actions'].items():
                if key not in ('battle.enter','battle.tick'):program['actions'][key]=value
            program['actions']['battle.tick']=rules['actions']['battle.tick']
            for case in cases:
                actor,target,animation=case['actor'],case['target'],case['animation']
                # Drain failures use the real drain record with zero accuracy;
                # physical hit/miss variants are independently covered above.
                record=animation if not enemy_mode else 9 if enemy_alt and case['kind']==6 else 3 if enemy_alt else 1
                changes=[dict(op='set',path=['random_seed'],value=0)]
                changes += [dict(op='set',path=['battle_slots',str(slot),'hp'],value=stats['hp']) for slot,stats in rules['initial_world']['battle_slots'].items()]
                changes += [dict(op='set',path=['battle_slots',str(slot),'status7c'],value=0) for slot in range(11)]
                if choreography:
                    changes += [dict(op='set',path=['battle_formations'],value=copy.deepcopy(rules['initial_world']['battle_formations']))]
                    changes += [dict(op='set',path=['battle_slots',slot,field],value=copy.deepcopy(stats[field])) for slot,stats in rules['initial_world']['battle_slots'].items() if stats['filled'] for field in ('row','member','home')]
                changes += [dict(op='set',path=['battle_slots',str(actor),'special_accuracy'],value=0 if case['kind']==6 else 100)]
                if party_lethal:
                    changes += [dict(op='set',path=['battle_slots',str(target),'hp'],value=1),dict(op='set',path=['battle_slots',str(target),'max_hp'],value=1)]
                if commit:
                    changes += [dict(op='set',path=['battle_slots',str(actor),'ap_stock'],value=0)]
                    changes += [dict(op='set',path=['battle_slots',str(target),'hp'],value=1 if lethal or party_lethal else 1000),dict(op='set',path=['battle_slots',str(target),'max_hp'],value=1 if lethal or party_lethal else 1000)]
                    changes += [dict(op='set',path=['battle',key],value=value) for key,value in dict(phase='player',active_slot=actor,remaining_ap=3,chain=0,player_request=0,player_started=0,player_finished=0,formation_committed=False).items()]
                    changes += [dict(op='set',path=['battle','controls',key],value=value) for key,value in dict(enabled=controls,seen=0,menu_enabled=menu,menu=5,ready=True,turn_seen=0,rendered_actor=-1,rendered_menu=-1,rendered_disabled=-1).items()]
                    changes += [dict(op='set',path=['input'],value=dict(buttons=0,pressed=0,serial=0))]
                    changes += [dict(op='set',path=['battle','cycle','turn_requested'],value=1),dict(op='set',path=['battle','cycle','turn_completed'],value=0)]
                    program['actions'][case['action']]=dict(effects=changes);case['prepared']=True
                    continue
                # Forced result kinds would defeat this integration check.
                # Publish a real source record; select the matching root from
                # its prepared packet at runtime.
                plan=[]
                if choreography:plan.append(dict(kind='approach',target_mask=1<<target,delay=0))
                if choreography and not enemy_mode:plan.append(dict(kind='relocate',target_mask=1<<target,delay=0))
                if names:
                    assert enemy_mode and prepared
                    plan.append(dict(kind='show_name',name=11 if enemy_alt else 10))
                    case['name']=11 if enemy_alt else 10
                plan.extend(dict(kind='attack',damage_record=record,animation=animation,target_mask=1<<target) for _ in range(2))
                plan={str(index):action for index,action in enumerate(plan)}
                if enemy_mode:changes += [dict(op='set',path=['battle_ai','ready_slot'],value=actor),dict(op='set',path=['battle_ai','ready_program'],value='turn'),dict(op='set',path=['battle_ai','plan'],value=plan),dict(op='set',path=['battle_ai','plan_length'],value=len(plan))]
                else:changes += [dict(op='set',path=['battle','player_plan'],value=dict(actions=plan,length=len(plan)))]
                changes += [dict(op='set',path=['battle','action_queue','expected_actor'],value=str(actor)),dict(op='set',path=['battle','action_queue','expected_program'],value='turn' if enemy_mode else 'player.attack'),dict(op='add',path=['battle','action_queue','sequence_requested'],value=1)]
                program['actions'][case['action']]=dict(effects=changes)
                case['prepared']=True
            if menu:
                for actor in (0,1):
                    action=f'test.defend.{actor}'
                    changes=[dict(op='set',path=['input'],value=dict(buttons=0,pressed=0,serial=0))]
                    changes += [dict(op='set',path=['battle',key],value=value) for key,value in dict(phase='player',active_slot=actor,remaining_ap=3,chain=0,player_request=0,player_started=0,player_finished=0,formation_committed=False).items()]
                    changes += [dict(op='set',path=['battle','cycle','turn_requested'],value=actor+2),dict(op='set',path=['battle','cycle','turn_completed'],value=actor+1)]
                    changes += [dict(op='set',path=['battle','controls',key],value=value) for key,value in dict(enabled=True,seen=0,menu_enabled=True,menu=1,navigation_armed=0,ready=True,turn_seen=0,rendered_actor=-1,rendered_menu=-1,rendered_disabled=-1).items()]
                    changes += [dict(op='set',path=['battle_slots',str(slot),key],value=value) for slot in (actor,3) for key,value in dict(filled=True,mounted=False,hp=1000,status7c=0,entity_flags=0,commands_enabled=0).items()]
                    program['actions'][action]=dict(effects=changes);defend_cases.append(dict(actor=actor,action=action,completed=actor+2))
            BattleCinematicCompiler.link_on_foot_queue(program,effects,clips,movements=movements if choreography else None,deaths=death_clips,party_deaths=party_deaths)
        if party_deaths and '--voices' in sys.argv:
            from asset_pipeline.audio_assets import AudioAssetImporter
            effects.world.setdefault('_voices',dict(enabled=True,seen=0))
            voice_requests=[('sprite_sound',descriptor['voice_sample'],f'sound/battle.sprite.{descriptor["voice_sample"]}') for descriptor in party_deaths.values()]
            assets.update(AudioAssetImporter.install(disc,folder,voice_requests))
            if party_death:
                for case in cases:
                    descriptor=party_deaths[case['actor']]
                    case.update(voice_asset=f'battle.sprite.{descriptor["voice_sample"]}',voice_tick=descriptor['voice_tick']+1)
        effects.finalize(program)
        symbols={original:short for short,original in program['source']['symbols'].items()}
        for case in cases:
            case['action']=symbols.get(case['action'],case['action']);case['root']=symbols.get(case['root'],case['root'])
            if choreography:case['return_root']=symbols[movements[(case['actor'],case['target'],4)]['flow']['id']]
            if prepared:case['roots']={str(kind):symbols[result['flow']['id']] for (actor,target,animation,kind),result in clips.items() if (actor,target,animation)==(case['actor'],case['target'],case['animation'])}
        program_path=folder/'playback.json';program_path.write_text(json.dumps(program,separators=(',',':')));assets['battle.15.0.cinematic']=dict(file=program_path.name)
        print(f'XENO_BASIC_ATTACK_CATALOG bytes={program_path.stat().st_size} flows={len(program["catalog"])} pooled={len(effects.actors)}',flush=True)
        assert program_path.stat().st_size<24*1024*1024,'Basic attack catalog exceeds the bounded playback fixture budget.'
        offset=next((int(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--offset=')),0)
        limit=next((int(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--limit=')),len(cases)-offset);repeats=next((int(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--repeat=')),1)
        assert 0<=offset<len(cases) and 1<=limit<=len(cases)-offset and 1<=repeats<=100
        selected=[] if '--idle' in sys.argv or '--events-idle' in sys.argv else cases[offset:offset+limit]*repeats
        fixture=folder/'fixture.json';fixture.write_text(json.dumps(dict(assets=assets,cases=selected,defend_cases=defend_cases,party_death=party_death,death_roots={str(actor):symbols[clip['flow']['id']] for actor,clip in death_clips.items()},movement=movement_mode,choreography=choreography,idle='--idle' in sys.argv or '--events-idle' in sys.argv,events_idle='--events-idle' in sys.argv,live_extents='--live-extents' in sys.argv,effect_state=symbols.get('_pool','_pool'),pooled=len(effects.actors),source_actors=source_actors)))
        command=[os.environ.get('GODOT_BIN','godot-dotnet'),'--audio-driver','Dummy','--path',str(root)]
        if os.environ.get('XENO_RENDER_TEST')!='1':command.append('--headless')
        command+=['res://tests/validate_basic_attacks.tscn','--','--fixture='+str(fixture)]
        if os.environ.get('XENO_CAPTURE'):command.append('--capture='+os.environ['XENO_CAPTURE'])
        result=subprocess.run(command,timeout=300)
        assert result.returncode==0,result.returncode
        print(f'XENO_BASIC_ATTACK_ASSETS_PASS cases={len(selected)} library_variants={len(cases)} pooled_actors={len(effects.actors)} source_tasks={source_actors} source_vm=0')


if __name__=='__main__':main()
