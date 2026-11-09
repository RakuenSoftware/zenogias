"""Convert original save-point events and qualify native Save/Continue against owned assets."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import compile_disc_field,compile_disc_title
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    root=Path(__file__).resolve().parents[1];parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--assets-root',type=Path)
    parser.add_argument('--disc',type=Path,default=root/'disc1.bin')
    parser.add_argument('--field',type=int,choices=(5,15),default=15)
    parser.add_argument('--gear-graphics',action='store_true')
    parser.add_argument('--legacy',action='store_true')
    parser.add_argument('--legacy-equipment',action='store_true')
    parser.add_argument('--field-assets',type=Path,action='append',default=[])
    args=parser.parse_args();progress=7 if args.field==5 else 9
    with tempfile.TemporaryDirectory(prefix='xeno-native-save-') as temporary,XenogearsDisc(args.disc) as disc:
        folder=Path(temporary);program=compile_disc_field(disc,args.field,initial_progress=progress,party=[0],reachable_only=True)
        if program['errors']:raise ValueError(program['errors'])
        field=folder/'field.json';field.write_text(json.dumps(program));title=folder/'title.json';title.write_text(json.dumps(compile_disc_title(disc)))
        godot=os.environ.get('GODOT_BIN',str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64'))
        command=['gamescope','--backend','headless','-w','960','-h','672','-W','960','-H','672','--',godot,'--display-driver','x11','--audio-driver','Dummy','--rendering-method','gl_compatibility','--path',str(root),'res://tests/native_saves.tscn','--',f'--field={args.field}',f'--event=field.{args.field}.events={field}',f'--event=field.{args.field}.events.{progress}={field}','--event=title_events='+str(title)]
        if args.gear_graphics:command.append('--gear-graphics')
        if args.assets_root:command.append('--installation='+str(args.assets_root.resolve()))
        if args.legacy_equipment:command.append('--legacy-no-equipment')
        elif args.legacy:command.append('--legacy')
        for manifest in args.field_assets:command.append('--assets='+str(manifest.resolve()))
        result=subprocess.run(command,capture_output=True,text=True,timeout=60)
        if result.returncode or 'XENO_NATIVE_SAVEPOINT_PASS' not in result.stdout or 'ERROR: System.' in result.stderr:
            errors='\n'.join(line for line in result.stderr.splitlines() if any(term in line for term in ('Exception','ERROR: Cannot','ERROR: Native','   at Xeno.')))
            raise RuntimeError(result.stdout[-3000:]+errors)
        for line in result.stdout.splitlines():
            if line.startswith('XENO_'):print(line)


if __name__=='__main__':main()
