"""Build the route through the production converter, excluding cached gameplay assets."""
import argparse
import errno
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    repository=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--disc',type=Path,default=repository/'disc1.bin')
    parser.add_argument('--base-install',type=Path,default=repository/'assets/local/xenogears')
    parser.add_argument('--output',type=Path,default=repository/'.cache/fresh-route-install')
    parser.add_argument('--converted-assets',type=Path,help='Reuse a completed production conversion; no assets from the old campaign are retained.')
    parser.add_argument('--route-checks',action='store_true',help='Run world-map, ascent/story, interior and descent checks against this installation.')
    args=parser.parse_args()
    output=args.output.resolve();output.mkdir(parents=True,exist_ok=True)
    converted=args.converted_assets.resolve() if args.converted_assets else output/'conversion'
    with XenogearsDisc(args.disc) as disc:
        from asset_pipeline.xenogears_disc import unpack
        import struct
        mountain=disc.field(15);encounter_data=unpack(mountain[struct.unpack_from('<I',mountain,0x148)[0]:])
        active=tuple(index for index,weight in enumerate(encounter_data[0x200:0x210]) if weight)
        assert active==tuple(range(8)),('Original mountain formation table changed',active)
        if args.converted_assets:assets=json.loads((converted/'assets.json').read_text())
        else:
            assets=FieldAssetImporter.install_intro(disc,converted)
            (converted/'assets.json').write_text(json.dumps(assets))
        required={f'field.{field}' for field in (1,5,6,7,8,9,10,11,12,13,15,16,17,18,19,20,21,1024)}
        required.update(f'field.{field}.events' for field in (1,5,6,7,8,9,10,11,12,15,16,17,18,19,20,21,1024))
        required.update(f'battle.15.{encounter}{suffix}' for encounter in active for suffix in ('','.cinematic'))
        required.update(('rig.8','rig.8.definition'))
        assert required<=assets.keys(),sorted(required-assets.keys())
        for encounter in active:
            battle=json.loads((converted/assets[f'battle.15.{encounter}.cinematic']['file']).read_text())
            assert battle['catalog']==[] and battle.get('template_assets') and 'flow_templates' not in battle['configuration'],('Unshared installed battle program',encounter)
            templates={key:json.loads((converted/assets[key]['file']).read_text()) for key in battle['template_assets']}
            flows=[json.loads((converted/assets[key]['file']).read_text()) for key in battle['catalog_assets']]
            instances=[flow for flow in flows if 'template' in flow]
            symbols=battle['source']['symbols']
            calculations=[flow for flow in flows if symbols.get(flow['id'],flow['id']).startswith(('battle.rules.physical.','battle.rules.drain.','battle.rules.post.'))]
            assert calculations and all('template' in flow and flow.get('bindings') for flow in calculations),('Attack calculations lost their shared bound routines',encounter)
            physicals=[flow for flow in calculations if symbols.get(flow['id'],flow['id']).startswith('battle.rules.physical.')]
            assert len({flow['template'] for flow in physicals})==1,('Physical damage expanded by actor, target or character profile',encounter)
            assert all(not any(name.startswith(('calculate.','post.','apply.')) for name in flow.get('nodes',{})) for flow in flows if symbols.get(flow['id'],flow['id']).startswith('battle.action_calculation.')),('Queue copied shared calculation bodies',encounter)
            assert instances and all(flow['template'] in templates and 'nodes' not in flow and isinstance(flow.get('context_path'),list) and flow['context_path'] for flow in instances),('Invalid native program instance',encounter)
            stored_nodes=sum(len(flow.get('nodes',{})) for flow in flows)+sum(len(body['nodes']) for body in templates.values())
            assert all(flow.get('journal_transitions') is False for flow in flows),('Imported instructions still emit transition journals',encounter)
            assert 'battle_frames' in battle['world'] and all('frame_height' not in record for record in battle['world']['battle_slots'].values()),('Presentation dimensions pollute roster records',encounter)
            assert stored_nodes==battle['source']['shared_programs']['stored_nodes']<battle['source']['shared_programs']['original_nodes'],('Playback program expanded during installation',encounter)
        for resource,animation in ((0,12),(8,7)):
            definition=json.loads((converted/assets[f'rig.{resource}.definition']['file']).read_text())
            assert str(animation) in definition['plans'],('Missing source flyover animation',resource,animation)
        for field in (1,9,10,11,12,15,16,17,18,19,20,21):
            program=json.loads((converted/assets[f'field.{field}.events']['file']).read_text())
            assert not program['errors'] and program['source']['initial_progress'] is None,(field,program.get('errors'))
            bundle=disc.field(field)
            from asset_pipeline.xenogears_disc import unpack
            import struct
            script=unpack(bundle[struct.unpack_from('<I',bundle,0x144)[0]:])
            assert program['source']['script_sha256']==hashlib.sha256(script).hexdigest(),field
    original=json.loads((args.base_install/'manifest.json').read_text());base=args.base_install/original.get('content_dir','')
    records={}
    # Reuse only unchanged logos/title/disc archives. Every field, character,
    # battle, font, sound and world-map resource comes from this conversion.
    for key,record in original['assets'].items():
        if key not in ('boot_movie','opening_movie','stars_movie','title','title_events','disc1_archive','disc2_archive') and not key.startswith('menu_'):continue
        source=base/record['file'];relative=Path('boot')/record['file'];target=output/relative;target.parent.mkdir(parents=True,exist_ok=True)
        if target.exists():target.unlink()
        try:os.link(source,target)
        except OSError as error:
            if error.errno!=errno.EXDEV:raise
            shutil.copyfile(source,target)
        records[key]=dict(record,file=str(relative))
    for key,record in assets.items():
        source=converted/record['file'];relative=Path('campaign')/record['file'];target=output/relative;target.parent.mkdir(parents=True,exist_ok=True);shutil.copyfile(source,target)
        digest=hashlib.sha256(source.read_bytes()).hexdigest();assert record.get('sha256')==digest,key
        records[key]=dict(record,file=str(relative))
    manifest=dict(schema=4,display_aspect=[4,3],source_discs=original['source_discs'],assets=records)
    pending=output/'manifest.json.tmp';pending.write_text(json.dumps(manifest,separators=(',',':'))+'\n');pending.replace(output/'manifest.json')
    print(f'XENO_FRESH_ROUTE_INSTALL_PASS campaign_assets={len(assets)} fields=21 normal_encounters={len(active)} cached_campaign_assets=0 source_script_hashes=12',flush=True)
    if args.route_checks:
        for scene,arguments,timeout in (
            ('validate_worldmap',['--installation='+str(output),'--mountain'],240),
            ('validate_mountain',['--assets-root='+str(output),'--traverse'],480),
            ('validate_mountain',['--assets-root='+str(output),'--interiors'],240),
            ('validate_mountain',['--assets-root='+str(output),'--descent'],480),
        ):
            subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(repository),'res://tests/'+scene+'.tscn','--',*arguments],check=True,timeout=timeout)


if __name__=='__main__':main()
