"""Exercise owned-disc save-point events, atomic slots and title Continue."""
import argparse
import copy
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.xenogears_disc import XenogearsDisc
from asset_pipeline.field_events import compile_disc_field,compile_disc_title


def main():
    root=Path(__file__).resolve().parents[1]
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--assets-root',type=Path,required=True)
    parser.add_argument('--disc',type=Path,default=root/'disc1.bin')
    parser.add_argument('--synchronous-events',action='store_true',help='Check the synchronous clock instead of the normal background event worker.')
    parser.add_argument('--legacy-equipment',action='store_true',help='Restore a save from before equipped slots were imported.')
    parser.add_argument('--field',type=int,choices=(5,15),default=15,help='Original Lahan tutorial-room or Mountain Path save point.')
    args=parser.parse_args()
    with tempfile.TemporaryDirectory(prefix='xeno-saves-') as temporary,XenogearsDisc(args.disc) as disc:
        folder=Path(temporary)
        progress=7 if args.field==5 else 9
        program=compile_disc_field(disc,args.field,initial_progress=None if args.field==5 else progress,party=[0],reachable_only=True)
        assert not program['errors'],program['errors']
        checkpoint=next(flow for flow in program['catalog'] if flow['id']=='field.checkpoint')
        update=next(flow for flow in program['catalog'] if flow['id']==f'field.{args.field}.actor.0.script.1')
        observer=dict(id='test.observer',auto_start=True,when=update['when'],entry='read',nodes={'read':dict(transitions=[dict(automatic=True,effects=[dict(op='copy',path=['seen',axis],value_path=['vars',str(offset)]) for axis,offset in (('x',30),('z',32),('y',34))],end='complete')])})
        cases=[]
        for name,pending,complete,finish in (('restore',True,True,False),('initializing',True,False,False),('last_initializer',True,False,True),('ordinary_entry',False,True,False)):
            world=copy.deepcopy(program['world']);world['first_tick']=True;world['initialized_count']=len(world['entities'])-(not complete)
            world['checkpoint'].update(pending=pending,position=dict(x=1.125,z=2.25,y=.75));world['seen']=dict(x=-999,z=-999,y=-999)
            for offset in (30,32,34):world['vars'][str(offset)]=0
            observed=complete or finish;restored=pending and observed
            cases.append(dict(name='checkpoint_'+name,catalog=[observer,checkpoint],world=world,actions={'field.test':{},'field.initialize':dict(effects=[dict(op='add',path=['initialized_count'],value=1)])},dispatches=[dict(action='field.initialize')] if finish else [],ticks=2,
                expected=[dict(path=['checkpoint','pending'],value=pending and not restored)]+[dict(path=['seen',axis],value=amount if restored else 0 if observed else -999) for axis,amount in (('x',72),('z',144),('y',-48))],expected_command_counts={kind:int(restored) for kind in ('actor.position','actor.walkmesh','actor.face','camera.orbit')}))
        case_path=folder/'checkpoint-cases.json';case_path.write_text(json.dumps(cases))
        subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(case_path)],check=True,timeout=90)
        print('XENO_CHECKPOINT_BARRIERS_PASS cases=4 source_coordinates=1 initializer_barrier=1 ordinary_entry=1',flush=True)
        (folder/'field.json').write_text(json.dumps(program));(folder/'title.json').write_text(json.dumps(compile_disc_title(disc)))
        campaign=disc.initial_campaign_state()
        campaign['character_stats']['0'].update(hp=17,ep=3,physical_exp=3,ether_exp=5,physical_exp_remaining=13,ether_exp_remaining=11,proficiency_0=5,accessory_0=0)
        campaign['gold']=317
        campaign['inventory']['1']=3
        if 1 not in campaign['inventory_slots']['0']:
            empty=campaign['inventory_slots']['0'].index(-1);campaign['inventory_slots']['0'][empty]=1
        campaign['random_seed']=12345
        fixture=dict(field=args.field,progress=progress,save_actor='15' if args.field==5 else '60',background_events=not args.synchronous_events,legacy_equipment=args.legacy_equipment,capture=os.environ.get('XENO_CAPTURE',''),campaign=campaign,assets_root=str(args.assets_root.resolve()),field_program=str(folder/'field.json'),title_program=str(folder/'title.json'),save_root=str(folder/'saves'))
        (folder/'fixture.json').write_text(json.dumps(fixture))
        command=[os.environ.get('GODOT_BIN','godot-dotnet'),'--audio-driver','Dummy','--path',str(root)]
        if os.environ.get('XENO_RENDER_TEST')!='1':command.append('--headless')
        elif os.environ.get('XENO_DISPLAY_DRIVER'):command+=['--display-driver',os.environ['XENO_DISPLAY_DRIVER']]
        command+=['res://tests/validate_campaign_saves.tscn','--','--fixture='+str(folder/'fixture.json')]
        subprocess.run(command,check=True,timeout=180)


if __name__=='__main__':main()
