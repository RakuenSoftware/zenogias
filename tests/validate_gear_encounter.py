"""Install the original burning-Lahan player-controlled Gear battle for scene checks.

Run validate_gear_encounter.tscn on an isolated display with --assets=<export>/assets.json.
--field/--battle/--party install another Gear formation for a declared mounted party (for example
--field=64 --battle=1 --party=3 for Bart alone); run the scene with --battle=64.1 --pilot=3.
Pass the scene --world=<earned save> (and --progress=<min>..<max> for the story window it must be in) to fight
with the party at story strength; without it the scene keeps the New Game campaign. A defeat fails the scene.
Generated retail assets and programs remain local and ignored.
"""
import argparse
import json
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.battle_parties import BattleRoster
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',type=Path);parser.add_argument('--export',required=True,type=Path);parser.add_argument('--field',type=int,default=2);parser.add_argument('--battle',type=int,default=2);parser.add_argument('--party',default='0');parser.add_argument('--host-progress',type=int,default=8,help='story progress of the host field; match an earned save passed to the scene with --world=');parser.add_argument('--entry-only',action='store_true',help='rewrite gear-entry.json in an existing export');args=parser.parse_args();party=tuple(map(int,args.party.split(',')));folder=args.export.resolve()
    with XenogearsDisc(args.disc) as disc:
        assets=None if args.entry_only else BattleAssetImporter(disc,args.field,args.battle,roster=BattleRoster(party,True)).install(folder)
        # The host field is the qualified Fei mountain path; the entry event forms the requested party with
        # the field's own party operations (fe 18 / fe 19) before it mounts the slots (fe 41).
        entry=compile_disc_field(disc,15,initial_progress=args.host_progress,party=[0],reachable_only=True)
        formed=[operation for member in party if member!=0 for operation in (dict(op='array_add',path=['party'],value=member,unique=True,maximum_count=3),dict(op='array_add',path=['available_party'],value=member,unique=True))]
        if 0 not in party:formed.append(dict(op='array_remove',path=['party'],value=0))
        entry['catalog'].append(dict(id='test.gear.entry',entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,effects=formed+[dict(op='set',path=['party_state',str(slot),'mounted'],value=True) for slot in range(len(party))],commands=[dict(type='battle.play',args=dict(asset=0,resume=True),**{'await':True})],to='returned')]),returned=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','test.gear.entry']),end='complete')]))))
        (folder/'gear-entry.json').write_text(json.dumps(entry,separators=(',',':')))
        if assets is not None:(folder/'assets.json').write_text(json.dumps(assets,separators=(',',':')))
    print(f'XENO_GEAR_ENCOUNTER_EXPORT_PASS field={args.field} original_formation={args.battle} party={args.party} host_progress={args.host_progress} shared_battle_host=1')

if __name__=='__main__':main()
