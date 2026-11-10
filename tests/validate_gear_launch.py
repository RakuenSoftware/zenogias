"""Run fe ae, the Gear launch, on a dig field converted from the owned disc.

The field is converted unmodified and installed with its Gear drawing bank
(animation 4 included). Fei starts mounted, as the world map hands the party to
these fields; the field's own initializer enables the launch. The scene presses
the pad's jump button and checks the launch, the counter, the mid-air restart,
the landing and the launch's forward speed. Requires an owned installation for
the party drawings; pass --capture-prefix on an isolated display for captures.
"""
import argparse
import json
from pathlib import Path
import os
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.audio_assets import AudioAssetImporter
import asset_pipeline.field_events as field_events
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc')
    parser.add_argument('--installation',type=Path,required=True)
    parser.add_argument('--field',type=int,default=496,choices=(496,497,498,499,500,503),help='A field that issues fe ae.')
    parser.add_argument('--entry',type=int,default=0)
    parser.add_argument('--capture-prefix',type=Path)
    parser.add_argument('--keep',type=Path,help='Keep the converted program in this local folder.')
    args=parser.parse_args();root=Path(__file__).resolve().parents[1]
    godot=str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64')
    # This runs one field's original scripts. It does not add the field to the
    # verified campaign route, which the installer still guards.
    field_events.VERIFIED_FIELDS=field_events.VERIFIED_FIELDS|{args.field}
    with tempfile.TemporaryDirectory(prefix='xeno-gear-launch-') as temporary:
        temporary=Path(args.keep or temporary);temporary.mkdir(parents=True,exist_ok=True)
        with XenogearsDisc(args.disc) as disc:
            program=compile_disc_field(disc,args.field,party=[0])
            if program['errors']:raise SystemExit(f'Unconverted field events: {program["errors"]}')
            assets=FieldAssetImporter.install_fields(disc,temporary/'assets',(args.field,))
            requests={(command['type'].split('.')[0],int(command['args']['asset'])) for item in program['catalog'] for node in item['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])
                if str(command['args'].get('asset','')).isdigit() and ((command['type']=='music.play' and int(command['args']['asset'])!=255) or (command['type']=='sound.play' and int(command['args']['asset'])!=0))}
            requests.update(tuple(request) for request in program.get('audio_requests',[]))
            # The launch is silent; a field track the converter has no sample bank for is left out and reported.
            unavailable=[]
            for request in sorted(requests):
                try:assets.update(AudioAssetImporter.install(disc,temporary/'assets',[request]))
                except ValueError as error:
                    if not str(error).startswith('No original sample bank'):raise
                    unavailable.append(f'{request[0]}/{request[1]}')
        if not any(key.startswith('character.field-gear-') for key in assets):raise SystemExit('The field installed no Gear drawing bank.')
        program['world']['mounted']['0']=True
        program['gear_launch']=dict(field=args.field,entry=args.entry)
        # A controller that would play a track left out above cannot bind; the others run unchanged.
        silent=[index for index,item in enumerate(program['catalog']) if not any(f"{command['type'].split('.')[0]}/{command['args'].get('asset')}" in unavailable for node in item['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type'] in ('music.play','sound.play'))]
        if len(silent)!=len(program['catalog']):program['gear_launch']['controllers']=silent;unavailable.append('controllers_left_out='+','.join(item['id'] for index,item in enumerate(program['catalog']) if index not in silent))
        (temporary/'assets'/'assets.json').write_text(json.dumps(assets));fixture=temporary/'fixture.json';fixture.write_text(json.dumps(program))
        command=[godot,'--audio-driver','Dummy','--path',str(root),'res://tests/validate_gear_launch.tscn','--','--assets-root='+str(args.installation.resolve()),'--assets='+str(temporary/'assets'/'assets.json'),'--fixture='+str(fixture)]
        if args.capture_prefix:
            command=['gamescope','--backend','headless','-w','960','-h','672','-W','960','-H','672','--',godot,'--display-driver','x11','--rendering-method','gl_compatibility']+command[1:]+['--capture-prefix='+str(args.capture_prefix.resolve())]
        else:command.insert(1,'--headless')
        result=subprocess.run(command,capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_GEAR_LAUNCH_PASS' in result.stdout,result.stdout[-4000:]+'\n'.join(line for line in result.stderr.splitlines() if line.startswith(('ERROR','   at Xeno')))[-6000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_GEAR_LAUNCH_PASS' in line)+(' audio_not_installed='+','.join(unavailable) if unavailable else ''))


if __name__=='__main__':main()
