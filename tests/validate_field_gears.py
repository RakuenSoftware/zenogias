"""Exercise installed parked Gear drawings with an explicit, non-story boarding fixture."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path)
    parser.add_argument('--installation',required=True,type=Path)
    parser.add_argument('--field-assets',required=True,type=Path)
    args=parser.parse_args();root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(args.disc) as disc:program=compile_disc_field(disc,278,party=[0,2],reachable_only=True)
    commands=[dict(type='party.graphics',args=dict(gears=True,shadow_scale=1))]
    commands.extend(dict(type='actor.character',args=dict(actor=actor,asset=identity)) for actor,identity in (('4',0),('5',2)))
    commands.extend(dict(type='actor.gear',args=dict(actor=actor,slot=slot)) for slot,actor in enumerate(('1','2')))
    program['catalog']=[dict(id='fixture.initialize',auto_start=True,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=commands,end='complete')]))),dict(id='fixture.board',start_action='field.interact.1.2',repeatable=True,entry='start',nodes=dict(start=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.board',args=dict(actor='1'))],end='complete')])))]
    for slot in (0,2):
        program['catalog'].append(dict(id=f'fixture.signal.{slot}',repeatable=True,entry='query',nodes=dict(query=dict(transitions=[dict(automatic=True,commands=[dict(type='actor.gear_signal',args=dict(actor='4',slot=slot))],to='read')]),read=dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=['vars','1024'],value_path=['entities','4','query_value']),dict(op='copy',path=['vars','1026'],value_path=['entities','4','query_target_coordinate'])],end='complete')]))))
    program['interactions']={'1':dict(contact=False,interact=True)};program['actions']={};program['source']['player_actor']=4
    for slot,x in enumerate((128,256)):
        for offset,value in ((0x2a+slot*6,278),(0x2c+slot*6,x),(0x2e+slot*6,100)):
            program['world']['vars'][str(offset)]=value;program['source']['variable_signed'][str(offset)]=offset!=0x2a+slot*6
    with tempfile.TemporaryDirectory(prefix='xeno-field-gears-') as temporary:
        fixture=Path(temporary)/'fixture.json';fixture.write_text(json.dumps(program))
        result=subprocess.run([str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_gears.tscn','--','--assets-root='+str(args.installation),'--assets='+str(args.field_assets),'--fixture='+str(fixture)],capture_output=True,text=True,timeout=90)
        assert result.returncode==0 and 'XENO_FIELD_GEARS_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())


if __name__=='__main__':main()
