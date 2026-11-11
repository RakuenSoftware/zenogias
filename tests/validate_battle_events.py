"""Write the field program that launches one installed battle for validate_battle_events.tscn.

The battle itself comes from a production install (--assets-root of the scene). This only compiles
field 15 from the user's disc and appends a launch of formation 0, which the scene aliases to the
requested battle. Generated programs stay local and ignored.
"""
import argparse
import json
from pathlib import Path
import sys
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    parser=argparse.ArgumentParser(description=__doc__);parser.add_argument('disc',type=Path);parser.add_argument('--entry',required=True,type=Path)
    parser.add_argument('--on-foot',action='store_true',help='Leave the party on foot instead of mounting slot 0.')
    parser.add_argument('--mount-slots',default='0',help='Party slots the launch mounts (default 0), e.g. 0,1 for an earned two-member party.')
    parser.add_argument('--progress',type=int,default=8,help='Story progress of the earned --world the scene will load (default: a new campaign).')
    args=parser.parse_args()
    with XenogearsDisc(args.disc) as disc:
        entry=compile_disc_field(disc,15,initial_progress=args.progress,party=[0],reachable_only=True)
    effects=[] if args.on_foot else [dict(op='set',path=['party_state',str(int(slot)),'mounted'],value=True) for slot in args.mount_slots.split(',')]
    entry['catalog'].append(dict(id='test.battle.entry',entry='start',nodes=dict(
        start=dict(transitions=[dict(automatic=True,effects=effects,commands=[dict(type='battle.play',args=dict(asset=0,resume=True),**{'await':True})],to='returned')]),
        returned=dict(transitions=[dict(action='event.complete',when=dict(scope='facts',path=['command_id'],value_path=['_event_pending','test.battle.entry']),end='complete')]))))
    args.entry.write_text(json.dumps(entry,separators=(',',':')))
    print('XENO_BATTLE_EVENT_ENTRY_EXPORT_PASS host_field=15')

if __name__=='__main__':main()
