"""Install the S06-S09 route fields and battles through the production importers.

Fields: textures, models, walkmeshes and every sprite bank (FieldAssetImporter.install_fields), the reachable
route program of each field without a rejected slot, the special sprites and field Gear rigs those programs
select (with the programs they request, as install_intro selects them), and the disc resolution of every audio
request. Audio rendering needs the Godot host and is stopped right before it; movie ranges are checked against
the STR stream (pass --movies to transcode them as the installer does). Battles: BattleAssetImporter.install
for every formation in route_s06_s09.BATTLES, audio again resolved only.
"""
import argparse
import json
from pathlib import Path
import sys
import tempfile
from unittest.mock import patch

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline import route_s06_s09,audio_assets
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.character_assets import CharacterAssetImporter
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


class Resolved(Exception):pass


def commands(program):
    for flow in program['catalog']:
        for node in flow['nodes'].values():
            for edge in node['transitions']:yield from edge.get('commands',[])


def resolve_audio(disc,requests):
    def stop(*_,**__):raise Resolved()
    for kind,identifier in sorted({tuple(request[:2]) for request in requests}):
        with patch.object(audio_assets.subprocess,'run',stop),patch.dict('os.environ',GODOT_BIN='/nonexistent'):
            try:audio_assets.AudioAssetImporter(disc).render([(kind,identifier,Path('/nonexistent.wav'))])
            except Resolved:continue
        raise AssertionError(f'Audio {kind} {identifier} did not reach the host.')


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--disc',type=Path,default=repository/'disc1.bin')
    parser.add_argument('--fields',type=int,nargs='*',help='Only these route fields (default: all)')
    parser.add_argument('--no-battles',action='store_true')
    parser.add_argument('--battles-only',action='store_true',help='Skip the field installs (battles into one shared destination)')
    parser.add_argument('--movies',action='store_true')
    args=parser.parse_args()
    fields=tuple(args.fields) if args.fields else route_s06_s09.FIELDS
    assert set(fields)<=set(route_s06_s09.FIELDS),sorted(set(fields)-set(route_s06_s09.FIELDS))
    with XenogearsDisc(args.disc) as disc,tempfile.TemporaryDirectory(prefix='xeno-s06s09-') as folder:
        destination=Path(folder)
        if args.battles_only:fields=()
        assets=FieldAssetImporter.install_fields(disc,destination,fields)
        programs=[program for program in route_s06_s09.programs(disc) if program['source']['field'] in fields] if fields else []
        for program in programs:
            assert not program['errors'],(program['source']['field'],program['errors'])
        specials=sorted({command['args']['asset'] for program in programs for command in commands(program) if command['type']=='actor.special_animation'})
        for resource in specials:assets.update(CharacterAssetImporter(disc.file(disc.dirs[4]+0x77a+resource-2)).install(destination,f'special-{resource}'))
        rigs={}
        for program in programs:
            bindings={};animations=[]
            for command in commands(program):
                if command['type']=='actor.rig':rigs.setdefault(int(command['args']['asset']),set());bindings.setdefault(command['args']['actor'],set()).add(int(command['args']['asset']))
                elif command['type']=='rig.animation':animations.append(command['args'])
            for request in animations:
                for resource in bindings.get(request['actor'],()):rigs[resource].add(int(request['animation']))
        for resource,selected in sorted(rigs.items()):
            rig=RigAssetImporter(disc,resource);available=rig.parts(rig.data2[-2])
            rig.animation_ids=tuple(sorted(set(rig.animation_ids)|{animation for animation in selected if animation+1<len(available) and available[animation+1]}))
            assets.update(rig.install(destination))
        requests={(command['type'].split('.')[0],int(command['args']['asset'])) for program in programs for command in commands(program)
                  if str(command['args'].get('asset','')).isdigit() and ((command['type']=='music.play' and int(command['args']['asset'])!=255) or (command['type']=='sound.play' and int(command['args']['asset'])!=0))}
        requests.update(tuple(request) for program in programs for request in program.get('audio_requests',[]))
        resolve_audio(disc,requests)
        movies={command['args']['asset']:command['args'] for program in programs for command in commands(program) if command['type']=='movie.play' and command['args']['asset'].startswith('fmv/')}
        if args.movies:
            for asset,movie in sorted(movies.items()):
                assets[asset]=disc.install_movie(destination/(asset.replace('/','-')+'.ogv'),movie['file_number'],first_frame=movie.get('first_frame',1),final_frame=movie.get('frames') or None,sector_offset=movie.get('sector_offset',0))
        battles=0
        if not args.no_battles:
            battle_requests=[]
            def capture(cls,disc,destination,requests,*,cache=None):
                # Rendering needs the Godot host; an empty stand-in keeps the importer's own file reads working.
                battle_requests.extend(requests);Path(destination).mkdir(parents=True,exist_ok=True);out={}
                for request in requests:
                    filename=f'{request[0]}-{request[1]}.ogg';(Path(destination)/filename).write_bytes(b'')
                    out[request[2] if len(request)==3 else f'{request[0]}/{request[1]}']=dict(file=filename,sha256='0'*64)
                return out
            with patch.object(audio_assets.AudioAssetImporter,'install',classmethod(capture)):
                for field,formation in route_s06_s09.BATTLES:
                    if args.fields and not args.battles_only and field not in fields:continue
                    from asset_pipeline.battle_assets import BattleAssetImporter
                    assets.update(BattleAssetImporter(disc,field,formation).install(destination,audio_cache={}));battles+=1
            resolve_audio(disc,battle_requests)
        print(f'XENO_ROUTE_S06_S09_INSTALL fields={len(fields)} programs={len(programs)} specials={len(specials)} rigs={len(rigs)} audio={len(requests)} movies={len(movies)} battles={battles} assets={len(assets)}',flush=True)


if __name__=='__main__':main()
