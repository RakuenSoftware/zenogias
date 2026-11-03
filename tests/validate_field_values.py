"""Run synthetic field HP/EP and inventory instructions through the native WoL event runtime.

Requires a built Xeno .NET project and native engine library; no disc input.
"""
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from asset_pipeline.field_events import FieldEventCompiler


def main():
    cases=[]
    for name,code,party,fei,citan,expected in (
        ('first_slot','7b07008100',[2,0],10,5,{'0':10,'2':1}),
        ('second_slot','7b07008200',[2,0],10,5,{'0':3,'2':5}),
        ('all_slots','7b07008000',[2,0],10,5,{'0':3,'2':1}),
        ('variable','7b06040000',[2,0],10,5,{'0':3,'2':1}),
        ('missing_slot','7b07008300',[2,0],10,5,{'0':10,'2':5}),
        ('clamp_before_store','7bffff8100',[2,0],10,65535,{'0':10,'2':0}),
        ('zero_hp','7b07008100',[2,0],10,0,{'0':10,'2':1}),
        ('recovery','797a00',[2,0],10,5,None),
    ):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        compiled=FieldEventCompiler(bytes(header)+bytes.fromhex(code),field=17,party=[0]).compile()
        stats={str(i):dict(hp=i+4,max_hp=i+30,ep=2,max_ep=i+8) for i in range(11)}
        stats['0']['hp']=fei;stats['2']['hp']=citan
        expected_stats=json.loads(json.dumps(stats))
        if expected is None:
            for values in expected_stats.values():values.update(hp=values['max_hp'],ep=values['max_ep'])
        else:
            for character,hp in expected.items():expected_stats[character]['hp']=hp
        variables=compiled['variables'];variables['1030']=7
        cases.append(dict(name=name,catalog=[compiled['flow']],world=dict(character_stats=stats,party=party,vars=variables,entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['character_stats',person,stat],value=value) for person,values in expected_stats.items() for stat,value in values.items()]))
    for name,code,stock,expected in (
        ('remove_stack','3458801405 8d5880 3458801605 8d5880 8d5880 3458801805 00',{'88':2},[('1300',2),('1302',1),('1304',0)]),
        ('live_item_selector','351005580040 3410051405 351005590040 3410051605 00',{'88':2,'89':5},[('1300',2),('1302',5)]),
        ('missing_item','34 5880 1405 00',{},[('1300',0)]),
        ('missing_stack_removal','8d5880 3458801405 00',{},[('1300',0)]),
    ):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        compiled=FieldEventCompiler(bytes(header)+bytes.fromhex(code),field=17,party=[0]).compile()
        cases.append(dict(name=name,catalog=[compiled['flow']],world=dict(inventory=stock,vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['vars',key],value=value) for key,value in expected]))
    with tempfile.TemporaryDirectory(prefix='xeno-field-values-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(cases))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(Path(__file__).resolve().parents[1]),'res://tests/validate_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=30)
        assert result.returncode==0 and 'XENO_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())


if __name__=='__main__':main()
