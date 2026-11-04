"""Install an owned mountain encounter and play native turns through victory.

No damage, stats, playback receipts or outcome acknowledgements are supplied
by this fixture. The driver uses the original Defend/Attack menu through input.
Victory then advances the native Result sequence through keyboard input.
Remaining commands and actual retained-field return are separate boundaries.
"""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',nargs='?',default=str(root/'disc1.bin'))
    parser.add_argument('--battle',type=int,default=3)
    parser.add_argument('--party',default='all',help='Live membership/order, or all four Fei/Citan rosters.')
    parser.add_argument('--output',type=Path)
    parser.add_argument('--install-only',action='store_true')
    parser.add_argument('--near-level-up',action='store_true',help='Start from a legitimate campaign one EXP short of the next levels.')
    parser.add_argument('--reuse',action='store_true',help='Use the already installed package in --output.')
    args=parser.parse_args()
    with tempfile.TemporaryDirectory(prefix='xeno-normal-encounter-') as temporary,XenogearsDisc(args.disc) as disc:
        folder=args.output or Path(temporary);rosters=((0,),(2,),(0,2),(2,0)) if args.party=='all' else (tuple(map(int,args.party.split(','))),);party=rosters[0];start=time.monotonic()
        if args.reuse:
            assert args.output and (folder/'fixture.json').is_file(),'--reuse needs an installed --output folder.'
            assets=json.loads((folder/'fixture.json').read_text())['assets']
        else:assets=BattleAssetImporter(disc,15,args.battle).install(folder)
        for record in assets.values():
            path=folder/record['file']
            assert path.is_file() and hashlib.sha256(path.read_bytes()).hexdigest()==record['sha256'],path
        program=json.loads((folder/assets[f'battle.15.{args.battle}.cinematic']['file']).read_text())
        assert program['source']['normal_encounter'] and program['source']['character_library']==[0,2]
        assert program['world']['battle']['controls']['enabled'] and program['world']['battle']['controls']['menu_enabled']
        assert program['actions']['battle.enter']['effects'][0]['op']=='bind_roster'
        assert program['world']['party']==[] and not any(record['filled'] for record in program['world']['battle_slots'].values()),'Encounter installation bakes in participants.'
        assert not any(key.startswith('test.') for key in program['actions'])
        campaign={}
        if args.near_level_up:
            actors=disc.initial_campaign_state()['character_stats']
            for character in ('0','2'):
                for track in ('physical','ether'):
                    actors[character][track+'_exp']+=actors[character][track+'_exp_remaining']-1
                    actors[character][track+'_exp_remaining']=1
            campaign=dict(actors=actors)
        fixture=folder/'fixture.json';fixture.write_text(json.dumps(dict(assets=assets,battle=args.battle,party=list(party),campaign=campaign,near_level_up=args.near_level_up)))
        print(f'XENO_NORMAL_PACKAGE_INSTALL_PASS assets={len(assets)} flows={len(program["catalog"])} bytes={sum((folder/record["file"]).stat().st_size for record in assets.values())} seconds={time.monotonic()-start:.3f} original_assets=1 namespaced=1',flush=True)
        if args.install_only:return
        for party in rosters:
            fixture=folder/('fixture-'+ '-'.join(map(str,party))+'.json');fixture.write_text(json.dumps(dict(assets=assets,battle=args.battle,party=list(party),campaign=campaign,near_level_up=args.near_level_up)))
            command=[os.environ.get('GODOT_BIN','godot-dotnet'),'--audio-driver','Dummy','--path',str(root)]
            if os.environ.get('XENO_RENDER_TEST')!='1':command.append('--headless')
            command+=['res://tests/validate_normal_encounter.tscn','--','--fixture='+str(fixture.resolve())]
            if os.environ.get('XENO_CAPTURE'):command.append('--capture='+str(Path(os.environ['XENO_CAPTURE']).with_stem(Path(os.environ['XENO_CAPTURE']).stem+'-'+ '-'.join(map(str,party)))))
            result=subprocess.run(command,timeout=600)
            assert result.returncode==0,(party,result.returncode)
            print(f'XENO_LIVE_ROSTER_PASS members={party} same_package=1 reinstall=0',flush=True)
        for record in assets.values():assert hashlib.sha256((folder/record['file']).read_bytes()).hexdigest()==record['sha256'],'Roster changes rewrote installed content.'



if __name__=='__main__':main()
