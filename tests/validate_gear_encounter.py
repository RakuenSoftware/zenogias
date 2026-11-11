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
from asset_pipeline.battle_parties import BattleRoster,MountedPartyChoice
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',type=Path);parser.add_argument('--export',required=True,type=Path);parser.add_argument('--field',type=int,default=2);parser.add_argument('--battle',type=int,default=2);parser.add_argument('--party',default='0');parser.add_argument('--host-progress',type=int,default=8,help='story progress of the host field; match an earned save passed to the scene with --world=');parser.add_argument('--entry-only',action='store_true',help='rewrite gear-entry.json in an existing export');parser.add_argument('--orderings',default='',help='semicolon-separated slot orders to link the formation for (a MountedPartyChoice)');parser.add_argument('--per-ordering',action='store_true',help='link a MountedPartyChoice once per ordering (the cross-check) instead of once per slot and Gear');args=parser.parse_args();party=tuple(map(int,args.party.split(',')));folder=args.export.resolve()
    with XenogearsDisc(args.disc) as disc:
        # --orderings=<a,b;b,a>: install the formation as a MountedPartyChoice linked once per listed slot order
        # (battle_parties); the scene then fights whichever ordering --party forms.
        roster=BattleRoster(party,True)
        if args.orderings:
            orders=[tuple(map(int,order.split(','))) for order in args.orderings.split(';')]
            if party not in orders:raise SystemExit('--party must be one of --orderings.')
            pool=tuple(dict.fromkeys(member for order in orders for member in order))
            roster=MountedPartyChoice(pool,sizes=tuple(sorted({len(order) for order in orders})))
            if set(roster.orderings())!=set(orders):raise SystemExit(f'--orderings must be every ordering of the pool: {roster.orderings()}')
        importer=BattleAssetImporter(disc,args.field,args.battle,roster=roster)
        if args.per_ordering:importer.party_linking='ordering'
        assets=None if args.entry_only else importer.install(folder)
        # The host field is the qualified Fei mountain path; the entry event forms the requested party with
        # the field's own party operations (fe 18 / fe 19) before it mounts the slots (fe 41).
        entry=compile_disc_field(disc,15,initial_progress=args.host_progress,party=[0],reachable_only=True)
        # Fei leaves first (fe 19 00) when he is not the leader, so the adds (fe 18) form the exact slot order.
        formed=[] if party[0]==0 else [dict(op='array_remove',path=['party'],value=0)]
        formed+=[operation for member in party if member!=0 or party[0]!=0 for operation in (dict(op='array_add',path=['party'],value=member,unique=True,maximum_count=3),dict(op='array_add',path=['available_party'],value=member,unique=True))]
        entry['catalog'].append(dict(id='test.gear.entry',entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,effects=formed+[dict(op='set',path=['party_state',str(slot),'mounted'],value=True) for slot in range(len(party))],commands=[dict(type='battle.play',args=dict(asset=0,resume=True),**{'await':True})],to='returned')]),returned=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','test.gear.entry']),end='complete')]))))
        (folder/'gear-entry.json').write_text(json.dumps(entry,separators=(',',':')))
        if assets is not None:(folder/'assets.json').write_text(json.dumps(assets,separators=(',',':')))
    print(f'XENO_GEAR_ENCOUNTER_EXPORT_PASS field={args.field} original_formation={args.battle} party={args.party} orderings={args.orderings or args.party} linking={'ordering' if args.per_ordering or not args.orderings else 'slot'} host_progress={args.host_progress} shared_battle_host=1')

if __name__=='__main__':main()
