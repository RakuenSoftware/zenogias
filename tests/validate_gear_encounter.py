"""Install the original burning-Lahan player-controlled Gear battle for scene checks.

Run validate_gear_encounter.tscn on an isolated display with --assets=<export>/assets.json.
Generated retail assets and programs remain local and ignored.
"""
import argparse
import json
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_assets import BattleAssetImporter
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',type=Path);parser.add_argument('--export',required=True,type=Path);args=parser.parse_args();folder=args.export.resolve()
    with XenogearsDisc(args.disc) as disc:
        assets=BattleAssetImporter(disc,2,2).install(folder)
        entry=compile_disc_field(disc,15,initial_progress=8,party=[0],reachable_only=True)
        entry['catalog'].append(dict(id='test.gear.entry',entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,effects=[dict(op='set',path=['party_state','0','mounted'],value=True)],commands=[dict(type='battle.play',args=dict(asset=0,resume=True),**{'await':True})],to='returned')]),returned=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','test.gear.entry']),end='complete')]))))
        (folder/'gear-entry.json').write_text(json.dumps(entry,separators=(',',':')));(folder/'assets.json').write_text(json.dumps(assets,separators=(',',':')))
    print('XENO_GEAR_ENCOUNTER_EXPORT_PASS original_formation=2 shared_battle_host=1')

if __name__=='__main__':main()
