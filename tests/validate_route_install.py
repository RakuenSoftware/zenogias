"""Build the route through the production converter, excluding cached gameplay assets."""
import argparse
import errno
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_assets import FieldAssetImporter,YGGDRASIL_FIELDS,LAIR_FIELDS,LATE_DISC1_FIELDS
from asset_pipeline.battle_assets import BattleAssetImporter,CAVE_FIELDS
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--disc',type=Path,default=repository/'disc1.bin')
    parser.add_argument('--base-install',type=Path,default=repository/'assets/local/xenogears')
    parser.add_argument('--output',type=Path,default=repository/'.cache/fresh-route-install')
    parser.add_argument('--converted-assets',type=Path,help='Reuse a completed production conversion; no assets from the old campaign are retained.')
    parser.add_argument('--audio-cache-manifest',type=Path,help='Reuse hash-verified original audio streams only; fields, battles and rules are rebuilt.')
    parser.add_argument('--route-checks',action='store_true',help='Run world-map, ascent/story, interior and descent checks against this installation.')
    args=parser.parse_args()
    output=args.output.resolve();output.mkdir(parents=True,exist_ok=True)
    converted=args.converted_assets.resolve() if args.converted_assets else output/'conversion'
    with XenogearsDisc(args.disc) as disc:
        from asset_pipeline.xenogears_disc import unpack
        import struct
        mountain=disc.field(15);encounter_data=unpack(mountain[struct.unpack_from('<I',mountain,0x148)[0]:])
        active=tuple(index for index,weight in enumerate(encounter_data[0x200:0x210]) if weight)
        assert active==tuple(range(8)),('Original mountain formation table changed',active)
        audio_cache={}
        if args.audio_cache_manifest:
            cache_manifest=args.audio_cache_manifest.resolve();cached=json.loads(cache_manifest.read_text());cache_root=cache_manifest.parent/cached.get('content_dir','');cached=cached.get('assets',cached)
            original_executable=hashlib.sha256(disc.executable()).hexdigest()
            requests={(key.split('/')[0],int(key.split('/')[1]),key) for key in cached if key.startswith(('music/','sound/')) and key.split('/')[1].isdigit()}
            programs={cache_root/metadata['file'] for key,metadata in cached.items() if key.endswith('.cinematic') or key.startswith('field.') and '.events' in key}
            for file in programs:
                for request in json.loads(file.read_text()).get('audio_requests',[]):
                    kind,number=request[:2];requests.add((kind,number,request[2] if len(request)==3 else f'{kind}/{number}'))
            for kind,number,alias in requests:
                if alias not in cached:continue
                metadata=cached[alias];file=cache_root/metadata['file'];key=(disc,kind,number)
                if file.suffix!='.ogg' or key in audio_cache:continue
                payload=file.read_bytes()
                assert hashlib.sha256(payload).hexdigest()==metadata['sha256'],file
                assert metadata['source']['executable_sha256']==original_executable,file
                audio_cache[key]=(payload,metadata)
            print(f'XENO_ROUTE_AUDIO_CACHE verified_original_streams={len(audio_cache)} cached_fields=0 cached_battles=0 cached_rules=0',flush=True)
        if args.converted_assets:assets=json.loads((converted/'assets.json').read_text())
        else:
            assets=FieldAssetImporter.install_intro(disc,converted,audio_cache=audio_cache)
            (converted/'assets.json').write_text(json.dumps(assets))
        aveh_fields=(29,30,31,32,33,34,35,36,37,38,39,40,45,49,50,53,54,55,63,56,515,287,280,278,60,58,57,59,61,72,281,*CAVE_FIELDS,71,293,*YGGDRASIL_FIELDS,*LAIR_FIELDS)
        cave_formations={field:tuple(index for index,weight in enumerate(BattleAssetImporter(disc,field,0).encounter_weights) if weight) for field in CAVE_FIELDS}
        required={f'field.{field}' for field in (1,5,6,7,8,9,10,11,12,13,15,16,17,18,19,20,21,22,23,24,25,26,27,28,1024)+aveh_fields}
        required.update(f'field.{field}.events' for field in (1,5,6,7,8,9,10,11,12,15,16,17,18,19,20,21,22,23,24,25,26,27,28,1024))
        required.update(key for field in LATE_DISC1_FIELDS for key in (f'field.{field}',f'field.{field}.events'))
        required.update(f'field.{field}.events' for field in aveh_fields)
        required.update(('field.62','field.62.events.43'))
        required.update(f'battle.{field}.{formation}{suffix}' for field,formations in cave_formations.items() for formation in formations for suffix in ('','.cinematic','.combat'))
        required.update(f'battle.{field}.{battle}{suffix}' for field,battle in ((54,0),(55,1),(62,2),(70,15)) for suffix in ('','.cinematic','.combat'))
        desert=BattleAssetImporter(disc,53,0);desert_encounters=tuple(index for index,weight in enumerate(desert.encounter_weights) if weight)
        assert desert_encounters==(0,1,2,3)
        required.update(f'battle.53.{encounter}{suffix}' for encounter in desert_encounters for suffix in ('','.cinematic','.combat'))
        required.update(f'battle.15.{encounter}{suffix}' for encounter in active for suffix in ('','.cinematic','.combat'))
        required.update(f'battle.{field}.{encounter}{suffix}' for field,formations in ((58,(0,1,2)),(57,(0,1,2,3))) for encounter in formations for suffix in ('','.cinematic','.combat'))
        required.update(('rig.8','rig.8.definition','field.1024.1','field.1024.events.1'))
        forest_encounters=[]
        for field,scripted in ((22,(8,9)),(23,(14,)),(24,(15,))):
            table=BattleAssetImporter(disc,field,0)
            forest_encounters.extend((field,index) for index in sorted(set(scripted)|{index for index,weight in enumerate(table.encounter_weights) if weight}))
        required.update(f'battle.{field}.{encounter}{suffix}' for field,encounter in forest_encounters for suffix in ('','.cinematic','.combat'))
        assert required<=assets.keys(),sorted(required-assets.keys())
        for gear in (0,4):
            bank=json.loads((converted/assets[f'character.field-gear-{gear}']['file']).read_text())
            assert all(f'animation.9.{direction}' in bank['animations'] for direction in range(5)),('Missing original cave cooperation pose',gear)

        for field,encounter in [(15,index) for index in active]+[(53,index) for index in desert_encounters]:
            battle=json.loads((converted/assets[f'battle.{field}.{encounter}.cinematic']['file']).read_text())
            assert battle['battle_items']==[1,2,3] and all(any(clip['kind']=='item' and clip['actor']==slot for clip in battle['battle_clips']) for slot in range(3)),('Missing original healing item drawings',field,encounter)
            assert battle['source'].get('native_combat') and battle['catalog'] and battle['battle_clips'],('Missing native combat presentation',encounter)
            assert not any(battle.get(key) for key in ('actions','template_assets','catalog_assets')),('Displaced combat executor data installed',encounter)
            assert 'battle_slots' not in battle['world'] and 'roster' not in battle['world'],('Drawing programs contain copied character state',encounter)
            combat=json.loads((converted/assets[f'battle.{field}.{encounter}.combat']['file']).read_text())
            assert combat['schema']==1 and combat['field']==field and combat['formation']==encounter and combat['enemies'] and combat['decisions'],('Missing original native encounter',encounter)
            assert {profile['character'] for profile in combat['party_attacks']}=={0,2},('Missing Fei/Citan numeric attack definitions',encounter)
            assert all(0<=clip['starter']<len(battle['catalog']) for clip in battle['battle_clips']),('Unbound original drawing program',encounter)
            assert len(battle['battle_dependencies'])==len(battle['catalog']) and all(0<=target<len(battle['catalog']) for dependencies in battle['battle_dependencies'] for target in dependencies),('Invalid drawing dependencies',encounter)
            assert all(0<=reaction['program']<len(battle['catalog']) for reaction in battle['battle_reactions']),('Unbound original reaction program',encounter)
            identities=[(decision['source']['slot'],decision['source']['program']) for decision in combat['decisions']]
            assert len(identities)==len(set(identities)),('Duplicate original enemy decision owner',encounter)
        gear_resources=set()
        for field,encounter in ((2,1),(2,2),(2,3),(24,15),(54,0),(55,1),(62,2),(70,15))+tuple((field,formation) for field,formations in cave_formations.items() for formation in formations):
            document=json.loads((converted/assets[f'battle.{field}.{encounter}']['file']).read_text())
            drawing=json.loads((converted/assets[f'battle.{field}.{encounter}.cinematic']['file']).read_text())
            owners={str(actor['id']):actor['rig'] for actor in document['combatants']}
            clips={}
            for actor,resource in owners.items():
                assert resource.startswith(f'battle-{field}-{encounter}-'),('A battle rig has another encounter owner',field,encounter,resource)
                assert {'rig.'+resource,'rig.'+resource+'.definition'}<=assets.keys(),resource
                definition=json.loads((converted/assets['rig.'+resource+'.definition']['file']).read_text())
                clips[actor]={clip for plan in definition['plans'].values() for clip in plan['clips']}
            assert not gear_resources&set(owners.values()),('Conflicting installed battle rig identities',field,encounter)
            gear_resources.update(owners.values())
            commands=[command for flow in drawing['catalog'] for command in flow.get('enter_commands',[])+flow.get('end_commands',[])]+[command for flow in drawing['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])]
            for command in commands:
                if command['type']=='rig.animation' and command['args']['actor'] in clips:
                    assert set(command['args']['clips'])<=clips[command['args']['actor']],('Installed Gear drawing lost its original clips',field,encounter,command)
        for field,formations in cave_formations.items():
            for formation in formations:
                combat=json.loads((converted/assets[f'battle.{field}.{formation}.combat']['file']).read_text())
                assert {(profile['character'],profile['gear']) for profile in combat['party_attacks']}=={(0,0),(3,4)},('Missing source Fei/Bart Gear profiles',field,formation)
                assert '3' in combat['results']['unlock_profiles'],('Missing Bart progression',field,formation)
                if formation==1:
                    assert [enemy['mounted'] for enemy in combat['enemies']]==[True,False,False,False,False],('The mixed cave encounter lost its source bodies',field)
        generator=json.loads((converted/assets['field.69.events']['file']).read_text())
        for actor,period,count in ((14,1,0),(15,600,1)):
            flow=next(flow for flow in generator['catalog'] if flow['id']==f'field.69.actor.{actor}.script.3')
            effects=[effect for node in flow['nodes'].values() for edge in node['transitions'] for effect in edge.get('effects',[])]
            assert dict(op='set',path=['encounters','period'],value=period) in effects
            assert dict(op='set',path=['encounters','count'],value=count) in effects,('The original gondola must suppress encounters until both pilots return to their Gears',actor)
        assert not any(command['args'].get('actor') in ('253','254','255') for flow in generator['catalog'] for node in flow['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.visible'),('Unresolved original party visibility selector')
        for field in CAVE_FIELDS:
            live=BattleAssetImporter(disc,field,3);source=live.native_combat(live.party_characters,mounted_party=live.party_characters)
            drawing=json.loads((converted/assets[f'battle.{field}.3.cinematic']['file']).read_text())
            mounted={enemy['slot'] for enemy in source['enemies'] if enemy['mounted']}
            required_poses={(decision['source']['slot'],pose) for decision in source['decisions'] if decision['source']['slot'] in mounted for pose in decision['source']['pose_animation_ids']}
            installed_poses={(clip['actor'],clip['animation']) for clip in drawing['battle_clips'] if clip['kind']=='pose'}
            assert required_poses and required_poses<=installed_poses,('Missing source Gear pose playback',field,required_poses-installed_poses)
        wyrm=json.loads((converted/assets['battle.55.1.combat']['file']).read_text())
        weltall=next(profile for profile in wyrm['party_attacks'] if profile['character']==0 and profile['gear']==0)
        assert weltall['techniques']==[dict(ability=0,record=21,animation=48,cost=2,descriptor=0x1000,effect=6,prepare=-1)]
        for field,battle in ((15,0),(53,0),(24,15)):
            combat=json.loads((converted/assets[f'battle.{field}.{battle}.combat']['file']).read_text())
            fei=next(profile for profile in combat['party_attacks'] if profile['character']==0 and profile['gear']<0)
            assert fei['techniques']==[dict(ability=0,record=22,animation=30,cost=2,descriptor=0x1000,effect=14,prepare=17)]
        ambush=json.loads((converted/assets['battle.54.0']['file']).read_text())
        assert ambush['background_layers'][0]['lower_anchor_scale']==0
        assert ambush['background_layers'][1]['distance_scale']==dict(offset=2,step=.25,levels=256,quantum=1/64)
        flyover=json.loads((converted/assets['field.49']['file']).read_text())
        assert flyover['texture_strips']['0']['drawings'],('Missing original flyover texture animation')
        for resource,animation in ((0,12),(8,7)):
            definition=json.loads((converted/assets[f'rig.{resource}.definition']['file']).read_text())
            assert str(animation) in definition['plans'],('Missing source flyover animation',resource,animation)
        source_fields=(1,2,9,10,11,12,15,16,17,18,19,20,21,22,23,24,25,26,27,28)+aveh_fields
        for field in source_fields:
            program=json.loads((converted/assets[f'field.{field}.events']['file']).read_text())
            assert not program['errors'] and program['source']['initial_progress'] is None,(field,program.get('errors'))
            for action,definition in program['actions'].items():
                if action.startswith('field.interact.'):
                    slot=int(action.rsplit('.',1)[1]);priority=next(effect['value'] for effect in definition['effects'] if effect['path'][-1]=='priority')
                    assert priority==(3 if slot==2 else 4),('Interaction blocks higher-priority scene requests',field,action,priority)
            bundle=disc.field(field)
            from asset_pipeline.xenogears_disc import unpack
            import struct
            script=unpack(bundle[struct.unpack_from('<I',bundle,0x144)[0]:])
            assert program['source']['script_sha256']==hashlib.sha256(script).hexdigest(),field
            actors=struct.unpack_from('<I',script,0x80)[0];code=script[0x84+actors*64:]
            for actor,target in program['interactions'].items():
                if target.get('interact'):assert code[struct.unpack_from('<H',script,0x84+int(actor)*64+4)[0]]!=0,('Empty source talk target installed',field,actor)
        from asset_pipeline.field_events import compile_disc_title
        title=(json.dumps(compile_disc_title(disc),separators=(',',':'))+'\n').encode()
        (converted/'title-events.json').write_bytes(title)
        assets['title_events']=dict(file='title-events.json',sha256=hashlib.sha256(title).hexdigest())
    original=json.loads((args.base_install/'manifest.json').read_text());base=args.base_install/original.get('content_dir','')
    records={}
    # Reuse only unchanged logos/title/disc archives. Every field, character,
    # battle, font, sound and world-map resource comes from this conversion.
    for key,record in original['assets'].items():
        if key not in ('boot_movie','opening_movie','stars_movie','title','disc1_archive','disc2_archive') and not key.startswith('menu_'):continue
        source=base/record['file'];relative=Path('boot')/record['file'];target=output/relative;target.parent.mkdir(parents=True,exist_ok=True)
        if target.exists():target.unlink()
        try:os.link(source,target)
        except OSError as error:
            if error.errno!=errno.EXDEV:raise
            shutil.copyfile(source,target)
        records[key]=dict(record,file=str(relative))
    for key,record in assets.items():
        source=converted/record['file'];relative=Path('campaign')/record['file'];target=output/relative;target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source,target)
        digest=hashlib.sha256(source.read_bytes()).hexdigest();assert record.get('sha256')==digest,key
        records[key]=dict(record,file=str(relative))
    manifest=dict(schema=4,display_aspect=[4,3],source_discs=original['source_discs'],assets=records)
    pending=output/'manifest.json.tmp';pending.write_text(json.dumps(manifest,separators=(',',':'))+'\n');pending.replace(output/'manifest.json')
    qualification='XENO_ROUTE_INSTALL_PASS' if args.audio_cache_manifest or args.converted_assets else 'XENO_FRESH_ROUTE_INSTALL_PASS'
    print(f'{qualification} reused_original_audio={len(audio_cache) if args.audio_cache_manifest else 0} reused_conversion={int(args.converted_assets is not None)} campaign_assets={len(assets)} fields={sum(key.startswith("field.") and key.count(".")==1 for key in assets)} mountain_encounters={len(active)} forest_encounters={len(forest_encounters)} desert_encounters={len(desert_encounters)} cached_campaign_assets=0 source_script_hashes={len(source_fields)}',flush=True)
    if args.route_checks:
        for scene,arguments,timeout in (
            ('validate_worldmap',['--installation='+str(output),'--mountain'],240),
            ('validate_mountain',['--assets-root='+str(output),'--traverse'],480),
            ('validate_mountain',['--assets-root='+str(output),'--interiors'],240),
            ('validate_mountain',['--assets-root='+str(output),'--descent'],480),
        ):
            subprocess.run([os.environ.get('GODOT_BIN',str(repository/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64')),'--headless','--audio-driver','Dummy','--path',str(repository),'res://tests/'+scene+'.tscn','--',*arguments],check=True,timeout=timeout)


if __name__=='__main__':main()
