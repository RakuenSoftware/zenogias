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
from asset_pipeline.xenogears_disc import XenogearsDisc


def main():
    cases=[]
    # F7 expands to a separate timer flow. Later source initializers must
    # still read the parameters written after that synchronous native call.
    header=bytearray(0x104);struct.pack_into('<I',header,0x80,2);struct.pack_into('<H',header,0xc4,12)
    source=bytes(header)+bytes.fromhex('f704800180 350604c90240 00 350804060400 00')
    initializers=[FieldEventCompiler(source,field=65,actor=actor,slot=0).compile() for actor in range(2)]
    encounters=FieldEventCompiler.encounter_rules([0,1]+[0]*14,2)
    cases.append(dict(name='ordered_initializers_after_timer_expansion',actors=[dict(id=actor,position=[0,0,0],sprite=True) for actor in range(2)],catalog=encounters['catalog']+[item['flow'] for item in initializers],world=dict(entities={str(actor):dict(initialized=False) for actor in range(2)},initialized_count=0,vars={key:value for item in initializers for key,value in item['variables'].items()},encounters=encounters['world']),expected=[dict(path=['vars','1032'],value=713),dict(path=['initialized_count'],value=2)]))
    for party in ([0],[2,0]):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        compiled=FieldEventCompiler(bytes(header)+bytes.fromhex('fea4 00'),field=3,gear_owners=(0,2)).compile()
        stats={str(character):dict(gear_hp=1,gear_max_hp=0x123456+character,gear_fuel=2,gear_max_fuel=65000+character,hp=10,max_hp=30,ep=3,max_ep=7) for character in (0,2)}
        expected=[dict(path=['character_stats',person,key],value=values[maximum]) for person,values in stats.items() for key,maximum in (('gear_hp','gear_max_hp'),('gear_fuel','gear_max_fuel'),('hp','hp'),('ep','ep'))]
        cases.append(dict(name='aftermath_gears_'+str(party),catalog=[compiled['flow']],world=dict(character_stats=stats,party=party,vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=expected))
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
        cases.append(dict(name=name,catalog=[compiled['flow']],world=dict(inventory=stock,inventory_slots={str(category):[int(key) for key,quantity in stock.items() if quantity>0 and int(key)//256==category]+[-1]*(capacity-sum(quantity>0 and int(key)//256==category for key,quantity in stock.items())) for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS},vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['vars',key],value=value) for key,value in expected]))
    for name,code,stock,expected in (
        ('reward_new_item','8c5880 00',{},1),
        ('reward_existing_item','8c5880 00',{'88':98},99),
        ('reward_full_stack','8c5880 00',{'88':99},99),
        ('reward_selected_item','351005580040 8c1005 00',{},1),
        ('reward_selected_full_stack','351005580040 8c1005 00',{'88':99},99),
    ):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        compiled=FieldEventCompiler(bytes(header)+bytes.fromhex(code),field=15,party=[0]).compile()
        cases.append(dict(name=name,catalog=[compiled['flow']],world=dict(inventory=stock,inventory_slots={str(category):[int(key) for key,quantity in stock.items() if quantity>0 and int(key)//256==category]+[-1]*(capacity-sum(quantity>0 and int(key)//256==category for key,quantity in stock.items())) for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS},vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['inventory','88'],value=expected)]))
    for name,total,extra in (('meal',54,4),('under_base',42,0),('byte_storage',310,4)):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        code=bytes.fromhex('fe6b')+struct.pack('<HH',0x8000|total,0x8000)+bytes.fromhex('fe69 1405 0080 00')
        compiled=FieldEventCompiler(bytes(header)+code,field=19,party=[0]).compile()
        cases.append(dict(name=name,catalog=[compiled['flow']],world=dict(character_stats={'0':dict(weight_base=50,weight_extra=0)},vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['character_stats','0','weight_extra'],value=extra),dict(path=['vars','1300'],value=50+extra)]))
    for name,party in (('stage_character',[0]),('already_staged',[0,2])):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        compiled=FieldEventCompiler(bytes(header)+bytes.fromhex('fe1802 fe1a 00'),field=15,party=party).compile()
        cases.append(dict(name=name,catalog=[compiled['flow']],world=dict(party=party,available_party=[0],vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['party','1'],value=2),dict(path=['vars','64'],value=2),dict(path=['vars','66'],value=255),dict(path=['available_party','1'],value=2)]))
    for name,existing,hole,item,expected in (('full_bank',150,None,200,0),('full_existing_stack',150,None,1,2),('first_hole',150,3,200,1)):
        stock={str(i+1):1 for i in range(existing)};slots={str(category):[-1]*capacity for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS};slots['0'][:existing]=list(range(1,existing+1))
        if hole is not None:stock[str(hole+1)]=0;slots['0'][hole]=-1
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1);compiled=FieldEventCompiler(bytes(header)+bytes([0x8c,item,0x80,0]),field=17,party=[0]).compile()
        checks=[dict(path=['inventory',str(item)],value=expected)]
        if hole is not None:checks += [dict(path=['inventory_slots','0',str(hole)],value=item),dict(path=['inventory_slots','0',str(hole+1)],value=hole+2)]
        stock.setdefault(str(item),0)
        cases.append(dict(name=name,catalog=[compiled['flow']],world=dict(inventory=stock,inventory_slots=slots,vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=checks))
    for code,value in (('fe3b0280 00',65531),('fe3a0280 00',65535)):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        compiled=FieldEventCompiler(bytes(header)+bytes.fromhex(code),field=17,party=[0,2]).compile()
        cases.append(dict(name='frame_'+code,catalog=[compiled['flow']],world=dict(party_frame_mask=65535,vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['party_frame_mask'],value=value)]))
    for name,code,flags0,flags4,expected0,expected4 in (
        ('reset_elevation','1e00',0x400b0,0x800,0x4000b0,0x800),
        ('clear_mecha_suppression','fe09008000',0xb0,0x800,0xb0,0),
        ('clear_box_flag','f804002000',0x20b0,0x800,0xb0,0x800),
        ('clear_projected_surface','f806800000',0xb0,0x880,0xb0,0x800),
        ('clear_primary_avoidance','ce00',0x8000b0,0x800,0xb0,0x800),
    ):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        compiled=FieldEventCompiler(bytes(header)+bytes.fromhex(code),field=15,party=[0]).compile()
        cases.append(dict(name=name,catalog=[compiled['flow']],world=dict(vars=compiled['variables'],entities={'0':dict(initialized=False,flags0=flags0,flags4=flags4,position=dict(y=3))},initialized_count=0),expected=[dict(path=['entities','0','flags0'],value=expected0),dict(path=['entities','0','flags4'],value=expected4)]))
    for opcode in (0x8f,0x90):
        for gold in (0,9,9999998,9999999):
            for amount in (0,10,32767,65535):
                header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
                code=bytes([opcode])+struct.pack('<H',0x400)+bytes([0])
                compiled=FieldEventCompiler(bytes(header)+code,field=5).compile();compiled['variables']['1024']=amount
                expected=min(9999999,gold+amount) if opcode==0x8f else max(0,gold-amount)
                cases.append(dict(name=f'gold_{opcode}_{gold}_{amount}',catalog=[compiled['flow']],world=dict(gold=gold,vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['gold'],value=expected)]))
    for gold,amount in ((0,0),(0,1),(99,99),(99,100),(9999999,4294967295)):
        header=bytearray(0xc4);struct.pack_into('<I',header,0x80,1)
        code=bytes([0x8e])+struct.pack('<IH',amount,11)+bytes.fromhex('87098000 87088000')
        compiled=FieldEventCompiler(bytes(header)+code,field=5).compile()
        cases.append(dict(name=f'gold_compare_{gold}_{amount}',catalog=[compiled['flow']],world=dict(gold=gold,vars=compiled['variables'],entities={'0':dict(initialized=False)},initialized_count=0),expected=[dict(path=['vars','0'],value=9 if gold>=amount else 8)]))
    # Deliberate import fixtures, completed before any live scene is constructed.
    for case in cases:
        state=case['world'];state.setdefault('character_stats',{})
        for character in range(11):
            record=state['character_stats'].setdefault(str(character),{})
            for key,value in dict(hp=1,max_hp=1,ep=0,max_ep=0).items():record.setdefault(key,value)
        state.setdefault('available_party',[0]);state.setdefault('assigned_gears',{});state.setdefault('mounted',{});state.setdefault('party',[0]);state.setdefault('gold',0);state.setdefault('random_seed',0);state.setdefault('vars',{})
        state['inventory']={**{str(item):0 for item in range(512)},**state.get('inventory',{})};state.setdefault('inventory_slots',{str(category):[-1]*capacity for category,_,_,capacity in XenogearsDisc.INVENTORY_BANKS})
        for actor in state['entities'].values():
            for key,value in dict(enabled=True,update_tick=0,flags0=0,flags4=0,destination=dict(x=0,z=0),dialogue_style=dict(x=0,y=0,width=0,height=0,flags=0)).items():actor.setdefault(key,value)
        case.update(source=dict(variable_signed={name:True for name in state['vars']}),interactions={})
    with tempfile.TemporaryDirectory(prefix='xeno-field-values-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(cases))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(Path(__file__).resolve().parents[1]),'res://tests/native_field_values.tscn','--','--cases='+str(fixture)],capture_output=True,text=True,timeout=30)
        assert result.returncode==0 and 'XENO_NATIVE_FIELD_VALUES_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout.strip())


if __name__=='__main__':main()
