"""Export original burning-Lahan Gear attacks for typed scene qualification.

This qualifies presentation and its original completion receipts, not player
controls, fuel expenditure, damage calculation or campaign battle completion.
"""
import argparse
import hashlib
import json
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_cinematic import BattleCinematicCompiler
from asset_pipeline.audio_assets import AudioAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path)
    parser.add_argument('--export',type=Path,required=True)
    # Another formation's mounted party and actions, e.g. Brigandier's Deathblows 7 and 11 in Calamity:
    # --field=70 --battle=15 --party=0,3 --actor=1 --actions=39,43
    parser.add_argument('--field',type=int,default=2);parser.add_argument('--battle',type=int,default=2);parser.add_argument('--party',default=None)
    parser.add_argument('--actor',default='0');parser.add_argument('--target',default='3');parser.add_argument('--actions',default='32,33,34')
    args=parser.parse_args();folder=args.export.resolve();folder.mkdir(parents=True,exist_ok=True);actions=tuple(map(int,args.actions.split(',')))
    with XenogearsDisc(args.disc) as disc:
        arena=None
        if args.party is not None:
            from asset_pipeline.battle_assets import BattleAssetImporter
            from asset_pipeline.battle_parties import BattleRoster
            arena=BattleAssetImporter(disc,args.field,args.battle,roster=BattleRoster(tuple(map(int,args.party.split(','))),True))
        compiler=BattleCinematicCompiler(disc,args.field,args.battle,compact_identifiers=False,native_encounter=True,arena=arena)
        compiler.context['cinematic_without_damage_display']=True
        bootstrap=dict(id='test.prepare.gears',entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.rig',args=dict(actor=actor,asset=record['rig'])) for actor,record in compiler.context['actors'].items()],end='complete')])))
        compiler.program['catalog'].append(bootstrap)
        for action in actions:
            identifier=f'test.original.gear.{action}'
            compiler.program['catalog'].append(dict(id=identifier,entry='start',nodes=dict(
                start=dict(transitions=[dict(automatic=True,commands=[dict(type='battle.rig_action',args=dict(actor=args.actor,origin=args.actor,target=args.target,action=action,damage_type=0),**{'await':True})],to='finished')]),
                finished=dict(transitions=[dict(action='event.complete',end='complete')]))))
        for actor in compiler.context['actors']:
            if actor not in (args.actor,args.target):compiler.variant(actor,'0',actor,10,0)
        program=compiler.compile()
        document=compiler.arena.export(folder)
        for actor in document.get('combatants',[]):
            expected=compiler.context['actors'][str(actor['id'])]
            assert actor['position']==list(expected['position'].values()) and actor['rig']==expected['rig']
        assets={}
        for name,filename in document['textures'].items():
            key='graphics/test.gear.'+name
            assets[key]=dict(file=filename,sha256=hashlib.sha256((folder/filename).read_bytes()).hexdigest())
            document['textures'][name]=key
        for rig in compiler.rigs.values():assets.update(rig.install(folder))
        assets.update(compiler.effects.install(folder,document=document))
        assets.update(AudioAssetImporter.install(disc,folder,compiler.audio_requests))
        document['objects'].extend([dict(id=int(actor),model=-1,position=list(record['position'].values())) for actor,record in compiler.context['actors'].items()]+compiler.effects.actors)
        document['effect_actors']=compiler.effects.actors
        program['interactions']={}
        program['cases']=[dict(action=action,starter=next(i for i,f in enumerate(program['catalog']) if f['id']==f'test.original.gear.{action}')) for action in actions]
        program['rigs']=len(compiler.context['actors'])
        program['bootstrap']=next(i for i,f in enumerate(program['catalog']) if f['id']=='test.prepare.gears')
        for name,value in [('assets.json',assets),('arena.json',document),('program.json',program)]:
            (folder/name).write_text(json.dumps(value,separators=(',',':'))+'\n')
        print(f'XENO_GEAR_PLAYBACK_EXPORT_PASS field={args.field} battle={args.battle} actor={args.actor} actions={len(actions)} modeled_effects={len(compiler.effects.models)} original_roster=1 runtime_opcodes=0')

if __name__=='__main__':main()
