"""Build a mixed-form scene fixture from owned-disc combatants and drawing programs.

This arrangement is a regression fixture, not a recovered retail story battle.
First export tests/validate_native_encounters.py --export=<encounters.json>.
Then run validate_gear_encounter.tscn with --mixed --assets=<export>/assets.json.
No gameplay or drawing executor is substituted by this fixture.
"""
import argparse
from copy import deepcopy
import hashlib
import json
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.battle_cinematic import BattleCinematicCompiler
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc


def build(disc,folder,combat):
    folder.mkdir(parents=True,exist_ok=True)
    audio_cache={}
    if (folder/'assets.json').is_file():
        previous=json.loads((folder/'assets.json').read_text())
        for metadata in previous.values():
            file=folder/metadata['file']
            if file.suffix!='.ogg' or not file.is_file():continue
            kind,number=file.stem.rsplit('-',1);payload=file.read_bytes()
            if hashlib.sha256(payload).hexdigest()==metadata.get('sha256'):audio_cache[disc,kind,int(number)]=(payload,metadata)
    arena=BattleAssetImporter(disc,2,2);normal=BattleAssetImporter(disc,15,0)
    document=arena.export(folder);assets={};clips=[];reactions=[]
    actors={key:record for key,record in arena.event_context(arena.rig_importers())['actors'].items() if key in ('0','4')}
    for slot,row,side in ((1,combat['party_rows'][1],0),(3,combat['enemies'][0]['row'],3)):
        position=combat['positions'][row][side]
        actors[str(slot)]=dict(rig=None,position=deepcopy(position),center=deepcopy(position),height=1.5,radius=.5,layout=row,reaction_animations={1:1,8:8,9:9,10:12,11:12,12:12,13:12})
    for slot in (0,4):
        row=0 if slot==0 else combat['enemies'][1]['row']
        point=combat['gear_positions'][row][0 if slot==0 else 1]
        actors[str(slot)]['position']=deepcopy(point)
    geometry={actor:dict(record,extent_path=['battle_frames',actor,'frame_extent'],source_scale_path=['battle_slots',actor,'source_scale']) for actor,record in actors.items()}
    effects=BattleEffectCompiler(disc,geometry,clock_path=['presentation','actor_tick'],serial_actor_pool=True)
    assets.update(normal.install_party_sprites(folder,(2,),(0,1,21),effects=effects,battle_attack_voice_enabled=True))
    assets.update(normal.install_enemy_sprites(folder,(0,1),effects=effects))
    cinematic=BattleCinematicCompiler(disc,2,2,compact_identifiers=False,native_encounter=True,actors=actors)
    cinematic.program['source'].update(native_combat=True,variable_signed={})
    cinematic.program['world'].update(vars={},entities={},requests={},battle_drawing=[0,1,3,4])
    def starter(clip):
        identity=f'test.mixed.drawing.{len(clips)}';clip['starter']=identity;clips.append(clip)
        cinematic.program['catalog'].append(dict(id=identity,repeatable=True,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,effects=[dict(op='add',path=clip['request'],value=1)],end='complete')]))))
    for actor,profile,bank in ((1,2,'party.base.2'),(3,-1,f'enemy.{normal.configuration[0]}.{combat["enemies"][0]["type"]}')):
        target=4 if actor==1 else 0
        for animation in (2,3,4):
            root=effects.on_foot_action(bank,actor,target,animation,0,movement=True,destination_path=['battle','movement_goal'],profile=profile if actor<3 else None)
            starter(dict(actor=actor,character=profile,animation=animation,damage=0,kind='movement',request=root['request']))
        for animation in (8,9,10,12,15) if actor<3 else (8,9,10,12):
            root=effects.on_foot_action(bank,actor,target,animation,0,reaction=True,profile=profile if actor<3 else None,dynamic_target=True)
            reactions.append(dict(actor=actor,character=profile,animation=animation,origin=-1,request=root['request'],program=root['flow']['id'],generation=['battle_effects','_pool',f'reaction.{actor}','generation']))
        if actor==1:root=effects.party_death(2,actor,assets['character.battle-citan']['source']['death'])
        else:root=effects.on_foot_action(bank,actor,target,21,0,reaction=True,dynamic_target=True)
        starter(dict(actor=actor,character=profile,animation=21,damage=0,kind='death',request=root['request']))
        animations=range(7) if actor==1 else sorted({animation for flow in combat['decisions'] if flow['source']['slot']==actor for animation in flow['source']['animation_ids']})
        for animation in animations:
            for damage in (0,4,5) if actor==1 else (0,4,5,6):
                root=effects.on_foot_action(profile if actor==1 else bank,actor,target,animation,damage,profile=profile if actor==1 else None,destination_path=['battle','movement_goal'])
                starter(dict(actor=actor,character=profile,animation=animation,damage=damage,kind='attack',request=root['request']))
    def gear_drawing(actor,target,animation,damage,kind):
        identity=f'test.mixed.gear.{actor}.{target}.{animation}.{damage}.{kind}'
        cinematic.program['catalog'].append(dict(id=identity,repeatable=True,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=[dict(type='battle.rig_action',args=dict(actor=str(actor),origin=str(actor),target=str(target),action=animation,damage_type=damage),**{'await':True})],to='finished')]),finished=dict(transitions=[dict(action='event.complete',end='complete')]))))
        clips.append(dict(actor=actor,character=0 if actor==0 else -1,gear=0 if actor==0 else -1,target=target,animation=animation,damage=damage,kind=kind,starter=identity))
    for actor,targets in ((0,(3,4)),(4,(0,1))):
        animations=(32,33,34) if actor==0 else sorted({animation for flow in combat['decisions'] if flow['source']['slot']==actor for animation in flow['source']['animation_ids']})
        for target in targets:
            for animation,kind in ((2,'approach'),(4,'return')):gear_drawing(actor,target,animation,0,kind)
            for animation in animations:
                for damage in (0,4,5) if actor==0 else (0,4,5,6):gear_drawing(actor,target,animation,damage,'attack')
        for origin in ((3,) if actor==0 else (1,)):
            for animation in (8,9,10,12,15) if actor==0 else (8,9,10,12):
                identity=f'test.mixed.reaction.{actor}.{origin}.{animation}';path=['battle_effects',identity]
                effects.world[identity]=dict(requested=0,running=0,completed=0)
                cinematic.program['catalog'].append(dict(id=identity,auto_start=True,repeatable=True,when=dict(path=path+['requested'],op='gt',value_path=path+['completed']),enter=[dict(op='copy',path=path+['running'],value_path=path+['requested'])],on_end=[dict(op='copy',path=path+['completed'],value_path=path+['running'])],entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=[dict(type='battle.rig_action',args=dict(actor=str(actor),origin=str(origin),target=str(origin),action=animation,damage_type=0),**{'await':True})],to='finished')]),finished=dict(transitions=[dict(action='event.complete',end='complete')]))))
                reactions.append(dict(actor=actor,character=0 if actor==0 else -1,gear=0 if actor==0 else -1,animation=animation,origin=origin,request=path+['requested'],program=identity))
    # Metadata participates in finalization, including pooled reaction generation reads.
    cinematic.program.update(battle_clips=clips,battle_reactions=reactions)
    program=cinematic.compile(effects=effects)
    indexes={flow['id']:index for index,flow in enumerate(program['catalog'])}
    for clip in program['battle_clips']:clip['starter']=indexes[clip['starter']]
    for reaction in program['battle_reactions']:reaction['program']=indexes[reaction['program']]
    program.update(battle_controllers=list(range(len(program['catalog']))),embedded_deaths=[0,4],interactions={},battle_heights=[[int(actor),int(record['height']*64)] for actor,record in actors.items()])
    program['battle_camera']=deepcopy(BattleRulesCompiler.CAMERA_FIT_COMMAND);program['battle_camera']['args_from']=dict(actors=['battle','action_camera_mask']);program['battle_camera']['args']['allow_empty']=True
    for rig in cinematic.rigs.values():assets.update(rig.install(folder))
    assets.update(effects.install(folder,document=document));assets.update(AudioAssetImporter.install(disc,folder,cinematic.audio_requests,cache=audio_cache))
    assets.update(arena.install_interface(folder,include_names=True));assets.update(arena.install_interface(folder,result_screen=True))
    interface=json.loads((folder/assets['battle.interface.'+str(arena.configuration[0])]['file']).read_text());marker=interface['target_marker'];model=len(document['models']);document['models'].append(marker['model'])
    document['target_markers']=[dict(actor=str(9000+slot),screen_scale=marker['screen_scale']) for slot in (0,1,3,4)]
    document['combatants']=[dict(id=int(actor),rig=record['rig'],position=list(record['position'].values()),target=4 if actor=='0' else 0) for actor,record in actors.items() if record['rig']]
    document['characters']=[dict(id=1,asset='battle-citan',position=list(actors['1']['position'].values())),next(record for record in normal.export(folder/'foot')['enemy_characters'] if record['id']==3)]
    document['characters'][1]['position']=list(actors['3']['position'].values())
    document['objects'].extend([dict(id=int(actor),model=-1,sprite=not bool(record['rig']),position=list(record['position'].values())) for actor,record in actors.items()]+effects.actors+[dict(id=9000+slot,model=model,position=[0,0,0]) for slot in (0,1,3,4)])
    document.update(presentation_hz=60,interface='battle.interface.'+str(arena.configuration[0]),result_interface='battle.result_interface',effect_actors=effects.actors)
    for name,filename in list(document['textures'].items()):
        if filename in assets:continue
        key='graphics/test.mixed.'+name;assets[key]=dict(file=filename,sha256=hashlib.sha256((folder/filename).read_bytes()).hexdigest());document['textures'][name]=key
    for suffix,value in (('',document),('.combat',combat),('.cinematic',program)):
        filename='battle-mixed'+suffix+'.json';(folder/filename).write_text(json.dumps(value,separators=(',',':')));assets['battle.2.2'+suffix]=dict(file=filename)
    entry=compile_disc_field(disc,15,initial_progress=8,party=[0,2],reachable_only=True)
    entry['catalog'].append(dict(id='test.mixed.entry',entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['party_state','0','mounted'],value=True)],commands=[dict(type='battle.play',args=dict(asset=0,resume=True),**{'await':True})],to='returned')]),returned=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','test.mixed.entry']),end='complete')]))))
    (folder/'gear-entry.json').write_text(json.dumps(entry,separators=(',',':')));(folder/'assets.json').write_text(json.dumps(assets,separators=(',',':')))
    print('XENO_MIXED_SCENE_EXPORT_PASS actors=4 mounted=2 on_foot=2 shared_catalog=1')


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',type=Path);parser.add_argument('--encounters',required=True,type=Path);parser.add_argument('--export',required=True,type=Path);args=parser.parse_args()
    combat=json.loads(args.encounters.read_text())['mixed_encounter']
    # This deliberate fixture makes both enemies exercise cross-form targets.
    # Their original damage records and drawing programs remain unchanged.
    for decision in combat['decisions']:
        for node in decision['nodes'].values():
            for edge in node['transitions']:
                for operation in edge.get('effects',[]):
                    if operation.get('command')=='xenogears.ai.choose_target':
                        operation['arguments']['mounted']=decision['source']['slot']==3
    with XenogearsDisc(args.disc) as disc:build(disc,args.export.resolve(),combat)

if __name__=='__main__':main()
