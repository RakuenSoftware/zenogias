"""Run an original mid-field party join (fe 18/fe 1a) through the native field owner.

The selected field is converted unmodified from the owned disc. Its original
party-change script is requested once after the field has settled; the joining
members' actors must be reset, run their own initializers again and gather on
the leader. Requires an owned installation for the party drawings.
"""
import argparse
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_assets import FieldAssetImporter
from asset_pipeline.audio_assets import AudioAssetImporter
import asset_pipeline.field_events as field_events
from asset_pipeline.field_events import compile_disc_field
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack


def staged_loads(root,godot):
    """Synthetic scripts for the staged-load word, which needs no drawing: fe 1a apart from its fe 18."""
    cases=[]
    for name,code,slot,party,marker,ticks in (
        # Bart has no actor here: the detached fe 1a consumes the staged load and continues.
        ('detached_load_consumes_the_staged_character','fe1803 3333 fe1a 350604c90240 00',2,[0,3],713,4),
        # Nothing is staged: retail parks on fe 1a for good.
        ('load_without_a_staged_character_parks','fe1a 350604c90240 00',2,[0],0,16),
        # During initialization fe 1a only clears the stage; a later detached fe 1a parks again.
        ('initializer_load_clears_the_stage','fe1803 fe1a 350604c90240 00',0,[0,3],713,4),
        # Identity 11, the field guest: fe 18 0b seats her in the free slot and stages her load like a roster
        # character's. The campaign holds eleven character records and none for her.
        ('field_guest_takes_a_party_slot','fe180b 3333 fe1a 350604c90240 00',2,[0,11],713,4),
    ):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1);struct.pack_into('<H',header,0x84+slot*2,1)
        compiled=field_events.FieldEventCompiler(bytes(header)+b'\x00'+bytes.fromhex(code),field=15,actor=0,slot=slot,party=[0]).compile()
        catalog=[compiled['flow']]
        if slot==0:
            struct.pack_into('<H',header,0x84+4,1)
            detached=field_events.FieldEventCompiler(bytes(header)+b'\x00'+bytes.fromhex('fe1a 350804c90240 00'),field=15,actor=0,slot=2,party=[0]).compile()
            catalog.append(detached['flow']);compiled['variables'].update(detached['variables'])
        state=dict(character_stats={str(character):dict(hp=1,max_hp=1,ep=0,max_ep=0) for character in range(11)},available_party=[0],assigned_gears={},mounted={},party=[0],gold=0,random_seed=0,vars=compiled['variables'],
            inventory={str(item):0 for item in range(512)},inventory_slots={str(category):[-1]*capacity for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS},initialized_count=0 if slot==0 else 1,first_tick=True,
            entities={'0':dict(initialized=slot!=0,enabled=True,update_tick=0,flags0=0,flags4=0,destination=dict(x=0,z=0),dialogue_style=dict(x=0,y=0,width=0,height=0,flags=0))},
            requests={'0.2':dict(requested=1,running=0,completed=0,priority=7,order=0)})
        expected=[dict(path=['vars','1030'],value=marker)]+[dict(path=['party',str(index)],value=party[index] if index<len(party) else 255) for index in range(3)]
        if slot==0:expected.append(dict(path=['vars','1032'],value=0))
        cases.append(dict(name=name,catalog=catalog,world=state,ticks=ticks,expected=expected,source=dict(variable_signed={variable:True for variable in state['vars']}),interactions={}))
    with tempfile.TemporaryDirectory(prefix='xeno-staged-load-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(cases))
        result=subprocess.run([godot,'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/native_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_NATIVE_FIELD_VALUES_PASS' in result.stdout,result.stdout[-4000:]+result.stderr[-6000:]
        print('XENO_STAGED_PARTY_LOAD_PASS',next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_FIELD_VALUES_PASS' in line).split(' ',1)[1])


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('disc',type=Path)
    parser.add_argument('--installation',required=True,type=Path)
    parser.add_argument('--field',type=int,default=625)
    parser.add_argument('--request',default='1.4',help='Original actor.script that changes the party, or "initial" when the field initializers do.')
    parser.add_argument('--initial-party',default='0,2')
    parser.add_argument('--party',default='0,1,9',help='Party the original script must leave.')
    parser.add_argument('--joined',default='1,9',help='Characters whose actors the script reinitializes.')
    parser.add_argument('--follows',default='',help='Joined characters whose own scripts must leave them following the leader.')
    parser.add_argument('--progress',type=int,help='Story progress (script variable 0) the field is entered with.')
    parser.add_argument('--entry',type=int,default=0)
    parser.add_argument('--whole-field',action='store_true',help='Run every original controller instead of the initializers and the party-change script.')
    parser.add_argument('--keep',type=Path,help='Keep the converted program in this local folder.')
    args=parser.parse_args();root=Path(__file__).resolve().parents[1]
    initial=[int(member) for member in args.initial_party.split(',')];follows=[int(member) for member in args.follows.split(',') if member]
    godot=str(root/'addons/wol_engine/.dependencies/godot-api/editor/Godot_v4.7.2-stable_mono_linux.x86_64')
    staged_loads(root,godot)
    # This qualifies one original script of the field. It does not add the
    # field to the verified campaign route, which the installer still guards.
    field_events.VERIFIED_FIELDS=field_events.VERIFIED_FIELDS|{args.field}
    joined=[int(member) for member in args.joined.split(',')]
    flow='' if args.request=='initial' else f'field.{args.field}.actor.{args.request.split(".")[0]}.script.{args.request.split(".")[1]}'
    with tempfile.TemporaryDirectory(prefix='xeno-party-join-') as temporary:
        temporary=Path(args.keep or temporary);temporary.mkdir(parents=True,exist_ok=True)
        with XenogearsDisc(args.disc) as disc:
            program=compile_disc_field(disc,args.field,party=initial,initial_progress=args.progress)
            assets=FieldAssetImporter.install_fields(disc,temporary/'assets',(args.field,))
            # Identity 11, the field guest, has a drawing bank of her own (directory 4, identity+5);
            # an installation from before she could join does not carry it.
            if 11 in joined+initial:assets.update(FieldAssetImporter.install_party_drawings(disc,temporary/'assets',(11,)))
            # The field's own music and sounds, requested as the installer requests them.
            requests={(command['type'].split('.')[0],int(command['args']['asset'])) for item in program['catalog'] for node in item['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[])
                if str(command['args'].get('asset','')).isdigit() and ((command['type']=='music.play' and int(command['args']['asset'])!=255) or (command['type']=='sound.play' and int(command['args']['asset'])!=0))}
            requests.update(tuple(request) for request in program.get('audio_requests',[]))
            assets.update(AudioAssetImporter.install(disc,temporary/'assets',requests))
            bundle=disc.field(args.field);script=unpack(bundle[struct.unpack_from('<I',bundle,0x144)[0]:])
        actors=struct.unpack_from('<I',script,0x80)[0];code=script[0x84+actors*0x40:];initializers={}
        for actor in range(actors):
            entries=struct.unpack_from('<2H',script,0x84+actor*64)
            if code[entries[0]]==0x16:initializers.setdefault(code[entries[0]+1],(actor,entries[1]!=0))
        lowered=[command for item in program['catalog'] if item['id']==flow for node in item['nodes'].values() for edge in node['transitions'] for command in edge.get('commands',[]) if command['type']=='actor.reinitialize']
        # --request=initial: the field's own initializers change the party before its party actors initialize.
        if args.request!='initial':assert sorted(int(command['args']['actor']) for command in lowered)==sorted(initializers[member][0] for member in joined),lowered
        program['world']['party']=initial
        program['party_reinitialization']=dict(field=args.field,entry=args.entry,request=args.request,flow=flow,party=[int(member) for member in args.party.split(',')],guests=joined.count(11),idle_ticks=4,ticks=120,
            joined=[dict(character=member,actor=initializers[member][0],updates=initializers[member][1],**(dict(follows=True) if member in follows else {})) for member in joined])
        if not args.whole_field:
            # Every original initializer, the kernel-word publisher, the script
            # under test and the joining actors' own update scripts.
            members={str(initializers[member][0]) for member in joined}
            program['party_reinitialization']['controllers']=[index for index,item in enumerate(program['catalog']) if item['id'] in ('field.source_tick',flow) or item['id'].endswith('.script.0') or item['id'].split('.')[3:4] in [[member] for member in members] and item['id'].endswith('.script.1')]
        (temporary/'assets'/'assets.json').write_text(json.dumps(assets));fixture=temporary/'fixture.json';fixture.write_text(json.dumps(program))
        result=subprocess.run([godot,'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_party_reinitialization.tscn','--','--assets-root='+str(args.installation.resolve()),'--assets='+str(temporary/'assets'/'assets.json'),'--fixture='+str(fixture)],capture_output=True,text=True,timeout=300)
        assert result.returncode==0 and 'XENO_PARTY_REINITIALIZATION_PASS' in result.stdout,result.stdout[-4000:]+'\n'.join(line for line in result.stderr.splitlines() if line.startswith(('ERROR','   at Xeno')))[-6000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_PARTY_REINITIALIZATION_PASS' in line))


if __name__=='__main__':main()
