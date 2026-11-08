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
    parser.add_argument('--installation',type=Path);parser.add_argument('--library',type=Path,required=True);parser.add_argument('--disc',type=Path,default=root/'disc1.bin')
    parser.add_argument('--profile-memory',action='store_true',help='Report managed, native and resident memory while the native battle is active.')
    parser.add_argument('--field-assets',type=Path,action='append',default=[])
    args=parser.parse_args()
    library_manifest=args.library/'assets.json'
    library=json.loads(library_manifest.read_text())
    assert all(f'battle.15.{n}.cinematic' in library for n in range(8))
    with tempfile.TemporaryDirectory(prefix='xeno-natural-encounter-') as temporary,XenogearsDisc(args.disc) as disc:
        folder=Path(temporary);program=compile_disc_field(disc,15,initial_progress=8,party=[0],reachable_only=True);assert not program['errors']
        program['world']['random_seed']=17
        (folder/'field.json').write_text(json.dumps(program,separators=(',',':')))
        fixture=dict(installation=str(args.installation.resolve()) if args.installation else '',library=str(args.library.resolve()),assets=library,program=str(folder/'field.json'),profile_memory=args.profile_memory,supplements=[str(path.resolve()) for path in args.field_assets])
        (folder/'fixture.json').write_text(json.dumps(fixture))
        godot=os.environ.get('GODOT_BIN',str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64'))
        command=['gamescope','--backend','headless','-w','960','-h','672','-W','960','-H','672','--',godot,'--display-driver','x11','--audio-driver','Dummy','--rendering-method','gl_compatibility','--path',str(root),'res://tests/validate_natural_encounter.tscn','--','--fixture='+str(folder/'fixture.json')]
        result=subprocess.run(command,capture_output=True,text=True,timeout=60)
        if result.returncode or 'XENO_NATURAL_ENCOUNTER_RETURN_PASS' not in result.stdout:raise RuntimeError(result.stdout[-3000:]+'\n'.join(line for line in result.stderr.splitlines() if any(term in line for term in ('System.', '   at Xeno.', 'ERROR: Native', 'ERROR: Cannot', 'Exception'))))
        for line in result.stdout.splitlines():
            if line.startswith('XENO_'):print(line)


if __name__=='__main__':main()
