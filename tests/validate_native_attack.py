"""Install an original on-foot attack as audiovisual events over native WOL combat.

Owned assets and generated programs stay private. No damage graphs or original
machine instructions are installed in the game.
"""
import argparse
import json
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.battle_effects import BattleEffectCompiler
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',nargs='?',type=Path,default=Path('disc1.bin'))
    parser.add_argument('--all-basic',action='store_true')
    parser.add_argument('--dynamic-reactions',action='store_true')
    parser.add_argument('--movement',action='store_true')
    parser.add_argument('--deathblows',action='store_true',help='Every on-foot Deathblow row (records and actions 7..13) of Fei and --second whose drawing converts.')
    parser.add_argument('--death',action='store_true')
    parser.add_argument('--party-death',action='store_true')
    parser.add_argument('--enemy-kind',type=int,choices=(0,1))
    parser.add_argument('--second',type=int,default=2,help='Party member drawn in slot 1 beside Fei (run the scene with the same --second).')
    parser.add_argument('--export',required=True,type=Path)
    args=parser.parse_args();folder=args.export;folder.mkdir(parents=True,exist_ok=True)
    with XenogearsDisc(args.disc) as disc:
        arena=BattleAssetImporter(disc,15,3 if args.enemy_kind==0 else 0);document=arena.export(folder)
        pair=(0,args.second);second=BattleAssetImporter.party_sprite_identifier(args.second)
        encounter=arena.native_combat(pair);enemy=arena.configuration[8]&127
        effects=BattleEffectCompiler(disc,{str(slot):dict(extent_path=['battle_frames',str(slot),'frame_extent'],source_scale_path=['battle_slots',str(slot),'source_scale']) for slot in (0,1,3)},clock_path=['presentation','actor_tick'],serial_actor_pool=True)
        assets=arena.install_party_sprites(folder,pair,(0,1,21) if args.party_death else (0,1),effects=effects,battle_attack_voice_enabled=args.party_death)
        assets.update(arena.install_enemy_sprites(folder,(0,1),effects=effects))
        origins=(0,) if args.dynamic_reactions else (0,1) if args.all_basic or args.deathblows else (0,)
        if args.movement or args.death or args.party_death:
            reactions=[]
        elif args.enemy_kind is None:
            reactions=[dict(actor=3,origin=-1 if args.dynamic_reactions else origin,animation=animation,request=effects.on_foot_action(f"enemy.1.{enemy}",3,origin,animation,0,reaction=True,dynamic_target=args.dynamic_reactions)["request"]) for origin in origins for animation in ((8,9,10,12,14,15) if args.deathblows or args.all_basic else (8,9,10,12))]
        else:
            reactions=[dict(actor=actor,origin=-1 if args.dynamic_reactions else 3,animation=animation,request=effects.on_foot_action(f'party.base.{character}',actor,3,animation,0,reaction=True,profile=character,dynamic_target=args.dynamic_reactions)["request"]) for character,actor in ((0,0),(2,1)) for animation in (8,9,10,12,15)]
        cases=[]
        if args.party_death:
            for character,actor in ((0,0),(args.second,1)):
                descriptor=assets['character.'+BattleAssetImporter.party_sprite_identifier(character)]['source']['death']
                clip=effects.party_death(character,actor,descriptor)
                cases.append(dict(actor=3,target=actor,animation=21,record=next(index for index,record in enumerate(encounter['enemy_attacks']) if record is not None and record['operation']=='physical'),damage=0,party_death=True,voice_tick=-1 if descriptor['voice_tick'] is None else descriptor['voice_tick'],voice_marker='' if descriptor['voice_sample'] is None else f"battle.voice.{descriptor['voice_sample']}",request=clip['request']))
        elif args.death:
            clip=effects.on_foot_action(f'enemy.1.{enemy}',3,0,21,0,reaction=True)
            cases.append(dict(actor=0,target=3,animation=21,record=0,damage=0,death=True,request=clip['request']))
        elif args.movement:
            for bank,actor,target,profile in (('party.base.0',0,3,0),(f'party.base.{args.second}',1,3,args.second),(f'enemy.1.{enemy}',3,0,None)):
                for animation in (2,3,4):
                    clip=effects.on_foot_action(bank,actor,target,animation,0,movement=True,destination_path=['battle','movement_goal'],profile=profile)
                    cases.append(dict(actor=actor,target=target,animation=animation,record=0,damage=0,movement=True,request=clip['request']))
        elif args.deathblows:
            rows=[]
            for character,actor in ((0,0),(args.second,1)):
                kit=next(kit for kit in encounter['party_attacks'] if kit['character']==character and kit['gear']<0)
                for entry in kit['foot_deathblows']:
                    if kit['records'][entry['record']] is None or not effects.foot_action_convertible(character,actor,3,entry['animation'],(0,4,5),profile=character):continue
                    rows.append(f"{character}:{entry['row']}")
                    # Sure-hit records (8000h) never graze a guarding target (80094ee4): no kind 5.
                    for damage in (0,4) if kit['records'][entry['record']].get('attack_flags',0)&0x8000 else (0,4,5):
                        clip=effects.on_foot_action(character,actor,3,entry['animation'],damage,profile=character)
                        cases.append(dict(actor=actor,target=3,animation=entry['animation'],record=entry['record'],damage=damage,request=clip['request']))
            if not cases:raise ValueError('No on-foot Deathblow drawing converts for these characters.')
            print('XENO_NATIVE_DEATHBLOW_ROWS '+' '.join(rows))
        elif args.enemy_kind is None:
            for character,actor in ((0,0),(args.second,1)) if args.all_basic else ((0,0),):
                kit=next(kit for kit in encounter['party_attacks'] if kit['character']==character and kit['gear']<0)
                for animation in range(7) if args.all_basic else (0,):
                    # A record with the sure-hit flag 8000h never grazes a guarding target (80094ee4 tests it before
                    # the entity +15a guard bit; tests/validate_physical_damage.py billy_*_guard), so kind 5 cannot occur.
                    sure=(((kit['records'][animation] or {}).get('attack_flags',0))&0x8000)!=0
                    for damage in ((0,4) if sure else (0,4,5)) if args.all_basic else (0,):
                        clip=effects.on_foot_action(character,actor,3,animation,damage,profile=character)
                        cases.append(dict(actor=actor,target=3,animation=animation,record=animation,damage=damage,request=clip['request']))
        else:
            attacks=set()
            for flow in encounter['decisions']:
                for node in flow['nodes'].values():
                    for edge in node['transitions']:
                        operands={operation['path'][-1]:operation['value'] for operation in edge.get('effects',[]) if operation.get('op')=='set' and operation.get('path',[])[:2]==['battle_ai','contexts'] and operation['path'][-1] in ('1','2')}
                        if '1' in operands and '2' in operands:attacks.add((operands['2'],operands['1']))
            if not attacks:raise ValueError('No original enemy attack/animation pairing was found.')
            for animation,record in sorted(attacks):
                for damage in (0,4,5) if encounter['enemy_attacks'][record]['operation']=='physical' else (0,6):
                    clip=effects.on_foot_action(f'enemy.1.{enemy}',3,0,animation,damage)
                    cases.append(dict(actor=3,target=0,animation=animation,record=record,damage=damage,request=clip['request']))
        effects.link_timelines();assets.update(effects.install(folder))
        assets.update(AudioAssetImporter.install(disc,folder,sorted(effects.audio_requests)))
        source_world=dict(vars={},entities={},requests={},battle_drawing=[0,1,3],battle_effects=effects.world,presentation=dict(effects_active=0))
        # A Deathblow's camera holds the target the encounter framed for the player's command (FieldView: the
        # battle camera fit to the actor and its target, snapped); give each Deathblow case that same shot.
        from asset_pipeline.battle_rules import BattleRulesCompiler
        def framing(case):
            if not args.deathblows:return []
            fit=dict(type='camera.fit',args=dict(BattleRulesCompiler.CAMERA_FIT_COMMAND['args'],actors=[str(case['actor']),str(case['target'])],snap=True))
            return [fit]
        starters=[dict(id=f'native.attack.request.{index}',repeatable=True,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=framing(case),effects=[dict(op='add',path=case['request'],value=1)],end='complete')])) ) for index,case in enumerate(cases)]
        for index,case in enumerate(cases):case['starter']=starters[index]['id']
        for reaction in reactions:reaction['generation']=['battle_effects','_pool','reaction.'+str(reaction['actor']),'generation']
        program=dict(cases=cases,battle_reactions=reactions,world=source_world,catalog=effects.catalog+starters,source=dict(native_combat=True,battle=0,variable_signed={}),interactions={})
        effects.finalize(program,stable_identifiers=True)
        indexes={flow['id']:index for index,flow in enumerate(program['catalog'])}
        for case in program['cases']:case['starter']=indexes[case['starter']]
        program['source'].pop('symbols',None)
        document['objects'].extend([dict(id=0,model=-1,sprite=True,position=document['party_slots'][0]['position']),dict(id=1,model=-1,sprite=True,position=document['party_slots'][1]['position']),dict(id=3,model=-1,sprite=True,position=document['enemy_characters'][0]['position'])]+effects.actors)
        document['characters']=[dict(id=0,asset='battle-fei'),dict(id=1,asset=second),dict(id=3,asset=f'enemy-1-{enemy}')]
        document['effect_actors']=effects.actors;document['combatants']=[]
        for name,filename in document['textures'].items():
            key='graphics/native-attack/'+name;assets[key]=dict(file=filename);document['textures'][name]=key
        (folder/'arena.json').write_text(json.dumps(document));(folder/'assets.json').write_text(json.dumps(assets))
        (folder/'program.json').write_text(json.dumps(program));(folder/'encounter.json').write_text(json.dumps(encounter))
        print(f'XENO_NATIVE_ATTACK_EXPORTED controllers={len(program["catalog"])} drawing_actors={len(effects.actors)}')


if __name__=='__main__':main()
