"""Exercise original movement encounters, native Escape and retained-field return."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1];parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--installation',type=Path,required=True);parser.add_argument('--library',type=Path,required=True);parser.add_argument('--disc',type=Path,default=root/'disc1.bin');parser.add_argument('--synchronous',action='store_true')
    parser.add_argument('--profile-memory',action='store_true',help='Measure allocation and retired-runtime collectibility; forced collection is confined to this diagnostic test.')
    parser.add_argument('--collect-live',action='store_true',help='Also collect while field and battle remain active to measure retained graphs; implies --profile-memory.')
    parser.add_argument('--hold-live-until',type=Path,help='Pause the collected live battle until this file exists, for an external heap capture; implies --collect-live.')
    args=parser.parse_args()
    library_manifest=args.library/('fixture.json' if (args.library/'fixture.json').is_file() else 'manifest.json')
    library=json.loads(library_manifest.read_text())['assets']
    assert all(f'battle.15.{n}.cinematic' in library for n in range(8))
    with tempfile.TemporaryDirectory(prefix='xeno-natural-encounter-') as temporary,XenogearsDisc(args.disc) as disc:
        folder=Path(temporary);program=compile_disc_field(disc,15,initial_progress=8,party=[0],reachable_only=True);assert not program['errors']
        (folder/'field.json').write_text(json.dumps(program,separators=(',',':')))
        fixture=dict(installation=str(args.installation.resolve()),library=str(args.library.resolve()),assets=library,program=str(folder/'field.json'),background=not args.synchronous,profile_memory=args.profile_memory or args.collect_live or bool(args.hold_live_until),collect_live=args.collect_live or bool(args.hold_live_until),hold_live_until=str(args.hold_live_until.resolve()) if args.hold_live_until else '')
        (folder/'fixture.json').write_text(json.dumps(fixture))
        subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_natural_encounter.tscn','--','--fixture='+str(folder/'fixture.json')],check=True,timeout=600)


if __name__=='__main__':main()
