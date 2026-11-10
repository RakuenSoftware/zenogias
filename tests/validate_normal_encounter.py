"""Install original mountain formations and qualify native campaign combat.

The disc supplies enemy decisions, numeric rules and audiovisual programs. The
scene test uses commands and actual playback, then resumes its retained field.
Owned assets and generated fixtures remain under the ignored local cache.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import time
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.field_events import compile_disc_field,compile_disc_title
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',nargs='?',type=Path,default=root/'disc1.bin')
    parser.add_argument('--battle',type=int,default=0)
    parser.add_argument('--party',default='all',help='Comma-separated live membership/order, or all four Fei/Citan orders.')
    parser.add_argument('--output',type=Path,default=root/'.cache/native-normal-encounter')
    parser.add_argument('--reuse',action='store_true')
    parser.add_argument('--interface-root',help='Qualify installed UI definitions through a res:// or user:// directory.')
    parser.add_argument('--install-family',action='store_true')
    parser.add_argument('--install-only',action='store_true')
    parser.add_argument('--escape',action='store_true')
    parser.add_argument('--defeat',action='store_true')
    parser.add_argument('--batch-death',action='store_true',help='Qualify one original enemy attack against two lethal party targets and their simultaneous death drawings.')
    parser.add_argument('--sequence-check',action='store_true',help='Qualify source-clocked delay, name, attack and return operations in the real renderer.')
    parser.add_argument('--wait-enemy',action='store_true')
    parser.add_argument('--heap-profile',action='store_true',help='Hold the prepared battle for 30 seconds for external managed-heap inspection.')
    parser.add_argument('--hold-result-confirm',action='store_true')
    parser.add_argument('--silent',action='store_true',help='Exercise the original silent-Result flag using a private input variant.')
    parser.add_argument('--near-level-up',action='store_true')
    parser.add_argument('--seed',type=int,default=0)
    parser.add_argument('--field-assets',type=Path,action='append',default=[],help='Supplement the owned installation with a local asset manifest.')
    parser.add_argument('--assets-root',type=Path,help='Owned installation to run against instead of the project default.')
    parser.add_argument('--capture',type=Path)
    args=parser.parse_args()
    if args.escape and args.defeat:parser.error('Choose escape or defeat for one qualification run.')
    if args.batch_death and not args.defeat:parser.error('--batch-death requires --defeat to qualify the original defeat return.')
    rosters=((0,),(2,),(0,2),(2,0)) if args.party=='all' else (tuple(map(int,args.party.split(','))),)
    if any(not party or len(set(party))!=len(party) or any(member not in (0,2) for member in party) for party in rosters):parser.error('Only the original Fei/Citan roster records are qualified here.')
    folder=args.output.resolve();folder.mkdir(parents=True,exist_ok=True);manifest=folder/'assets.json';started=time.monotonic()
    with XenogearsDisc(args.disc) as disc:
        importer=BattleAssetImporter(disc,15,args.battle)
        formations=tuple(index for index,weight in enumerate(importer.encounter_weights) if weight) if args.install_family else (args.battle,)
        assets=json.loads(manifest.read_text()) if args.reuse else importer.install(folder,encounters=formations)
        if not args.reuse:manifest.write_text(json.dumps(assets))
        for record in assets.values():
            path=folder/record['file']
            if not path.is_file() or hashlib.sha256(path.read_bytes()).hexdigest()!=record['sha256']:raise ValueError('Installed asset differs: '+str(path))
        for formation in formations:
            program=json.loads((folder/assets[f'battle.15.{formation}.cinematic']['file']).read_text())
            if not program['source'].get('native_combat') or program.get('actions') or program.get('catalog_assets') or program.get('template_assets'):raise ValueError('Reinstall this package with native combat and self-contained bound drawing programs.')
            if not program['catalog'] or not program['battle_clips']:raise ValueError('Missing original audiovisual programs.')
        print(f'XENO_NORMAL_BATTLE_INSTALL_PASS formations={len(formations)} assets={len(assets)} seconds={time.monotonic()-started:.3f} native_rules=1 native_drawings=1 no_combat_graphs=1',flush=True)
        if args.install_only:return
        title=folder/'qualification-title.json';title.write_text(json.dumps(compile_disc_title(disc)))
        for formation in formations:
            for party in rosters:
                field=compile_disc_field(disc,15,initial_progress=9,party=list(party),reachable_only=True)
                if field['errors']:raise ValueError(field['errors'])
                field['world']['available_party']=sorted(set(field['world']['available_party'])|set(party))
                field['world']['random_seed']=args.seed
                for member in party:
                    actor=field['world']['character_stats'][str(member)]
                    if args.near_level_up:
                        for track in ('physical','ether'):
                            actor[track+'_exp']+=actor[track+'_exp_remaining']-1;actor[track+'_exp_remaining']=1
                    if args.defeat:actor['hp']=1
                identifier='test.invoke.original.encounter'
                field['catalog'].append(dict(id=identifier,entry='invoke',nodes=dict(
                    invoke=dict(transitions=[dict(automatic=True,commands=[dict(type='battle.play',args=dict(asset=formation,resume=True),**{'await':True})],to='returned')]),
                    returned=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending',identifier]),end='complete')]))))
                field_path=folder/f'qualification-field-{formation}-{"-".join(map(str,party))}.json';field_path.write_text(json.dumps(field))
                godot=os.environ.get('GODOT_BIN',str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64'))
                command=['gamescope','--backend','headless','-w','960','-h','672','-W','960','-H','672','--',godot,'--display-driver','x11','--audio-driver','Dummy','--rendering-method','gl_compatibility','--path',str(root),'res://tests/native_encounter.tscn','--','--assets='+str(manifest),'--event=field.15.events='+str(field_path),'--event=title_events='+str(title)]
                if args.interface_root:command.append('--interface-root='+args.interface_root)
                if args.silent:
                    combat=json.loads((folder/assets[f'battle.15.{formation}.combat']['file']).read_text());combat['results']['silent_result']=True
                    silent=folder/f'qualification-silent-{formation}.json';silent.write_text(json.dumps(combat))
                    command.append(f'--event=battle.15.{formation}.combat={silent}')
                if args.assets_root:command.append('--assets-root='+str(args.assets_root.resolve()))
                for extra in args.field_assets:command.append('--assets='+str(extra.resolve()))
                if args.escape:command.append('--escape')
                if args.defeat:command.append('--defeat')
                if args.batch_death:command.append('--batch-death')
                if args.sequence_check:command.append('--sequence-check')
                if args.heap_profile:command.append('--heap-profile')
                if args.wait_enemy:command.append('--wait-enemy')
                if args.hold_result_confirm:command.append('--hold-result-confirm')
                if args.capture:command.append('--capture='+str(args.capture.with_stem(args.capture.stem+f'-{formation}-'+ '-'.join(map(str,party)))))
                result=subprocess.run(command,cwd=root,capture_output=True,text=True,timeout=100 if args.heap_profile else 60)
                marker='XENO_NATIVE_SEQUENCE_PRESENTATION_PASS' if args.sequence_check else 'XENO_NATIVE_DEFEAT_PASS' if args.defeat else 'XENO_NATIVE_ESCAPE_HOST_PASS' if args.escape else 'XENO_NATIVE_ENCOUNTER_PASS'
                if result.returncode or marker not in result.stdout or args.batch_death and 'XENO_NATIVE_DEATH_BATCH_PASS' not in result.stdout or 'ERROR: System.' in result.stderr:
                    failure=folder/f'qualification-{formation}-{"-".join(map(str,party))}.log'
                    failure.write_text(result.stdout+'\n'+result.stderr)
                    error=result.stderr.find('ERROR: System.')
                    detail=result.stderr[error:error+3500] if error>=0 else result.stderr[-2000:]
                    raise RuntimeError(f'Native formation {formation}, party {party} failed; complete output: {failure}\n'+result.stdout[-1800:]+detail)
                for line in result.stdout.splitlines():
                    if line.startswith(('XENO_NATIVE_COMBAT_','XENO_NATIVE_DEATH_BATCH_','XENO_NATIVE_SEQUENCE_PRESENTATION_')):print(line,flush=True)
                print(f'XENO_NATIVE_CAMPAIGN_BATTLE_PASS formation={formation} members={party} mode={"sequence" if args.sequence_check else "defeat" if args.defeat else "escape" if args.escape else "victory"} same_package=1',flush=True)


if __name__=='__main__':main()
