"""Compare complete native Item batches with owned calculation/use instructions."""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from tests.validate_battle_rules import world


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[2])
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    catalogs={};cases=[];consume=BattleRulesCompiler.item_consumption();apply=BattleRulesCompiler.damage_application()
    fields=((0x4c,'hp','H'),(0x4e,'max_hp','H'),(0x50,'ep','H'),(0x52,'max_ep','H'),(0x36,'status36','H'),(0x32,'status32','H'),(0x3a,'kill_tracker','H'),(0x7a,'commands_enabled','H'),(0x7c,'status7c','H'),(0x7e,'status7e','H'),(0x80,'status80','H'),(0x84,'status84','H'),(0x86,'status86','H'),(0x88,'status88','H'),(0x8a,'status8a','H'),(0x8c,'status8c','H'),(0x8e,'status8e','H'),(0xdc,'fuel','H'),(0xde,'max_fuel','H'),(0x104,'gear_hp','I'),(0x108,'gear_max_hp','I'),(0x120,'gear_status7c','H'))
    for identifier in (*range(1,21),*range(25,33)):
        record=items[identifier*16:(identifier+1)*16];flags=struct.unpack_from('<H',record,10)[0];timed=not flags&0xc000 and bool(flags&0xe00)
        package=BattleRulesCompiler.item_transaction(record,identifier,**(dict(attacker=4,modifier_target=3) if timed else {}));name=f'item.{identifier}'
        catalogs[name]=package['catalog']+consume['catalog']+apply['catalog']
        for scenario in ('ordinary','boost_convert','revive','mixed_gear','duration_context','passive_elements','prior_flags'):
            for mask in (0,1,7,0x40d):
                state=world();state['battle']['items']=copy.deepcopy(consume['initial_world']['battle']['items']);state['battle']['items'].update(copy.deepcopy(package['initial_world']['battle']['items']))
                state['battle']['items'].update(item=identifier,attacker=4,modifier_target=3,message=18,result_mask=0x42 if scenario=='prior_flags' else 0)
                state['battle']['items']['batch'].update(requested=1,mask=mask)
                state['battle']['items']['inventory']=dict(order=[46,identifier]+[0]*46,count=2)
                state['battle']['damage']={str(slot):dict(type=9,amount=13) for slot in range(11)}
                quantity=2 if mask==1 else 1
                state['inventory']={str(identifier):quantity,'46':3};state['inventory_slots']={'0':[-1,46,identifier]+[-1]*147}
                state['battle']['ability_targets']={str(slot):{str(i):1 for i in range(38)} for slot in range(11)}
                for actor in state['battle_slots'].values():actor.update(entity_flags=0,stop_ticks=19,status_timers={str(i):20+i for i in range(13)},status7e=0x4321,status84=0x1234,status88=0x2124,status8c=0x1234,commands_enabled=0x35)
                if scenario=='boost_convert':
                    for slot in ('0','2','3'):state['battle_slots'][slot].update(status86=0x80,status36=0x8000)
                if scenario=='revive':
                    for slot in ('0','2'):state['battle_slots'][slot].update(hp=0,status7c=0x8000)
                    state['battle_slots']['2'].update(command_loadout=2,status88=0x400)
                if scenario=='mixed_gear':state['battle_slots']['2'].update(mounted=True,entity_flags=0x80)
                if scenario=='duration_context':
                    state['battle_slots']['4']['status8a']=0x2000;state['battle_slots']['3'].update(status88=5,status8a=10)
                    for slot in ('0','2'):state['battle_slots'][slot]['status32']=0x40
                if scenario=='passive_elements':state['battle_slots']['0']['status8e']=0xf000;state['battle_slots']['2']['status8e']=0xf00
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0xc34b0,struct.pack('<I',0x800ccce8));cpu.mem_write(0xc3eac,struct.pack('<I',0x80110000));cpu.mem_write(0xd2d28,struct.pack('<I',0x80119000));cpu.mem_write(0xd2200,items[:0x300])
                cpu.mem_write(0xc3e04,b'\x04');cpu.mem_write(0xc3e34,struct.pack('<I',0x800ccce8+3*0x170))
                cpu.mem_write(0xd2c9e,struct.pack('<H',state['battle']['items']['result_mask']));cpu.mem_write(0xd2c98,struct.pack('<H',37));cpu.mem_write(0xd2caf,b'\x12')
                cpu.mem_write(0xc3d00,b'\x00');cpu.mem_write(0xd3670,b'\x01');cpu.mem_write(0xd2cb0,bytes([3,quantity]));cpu.mem_write(0xd2ce0,bytes([46,identifier]))
                for slot,actor in state['battle_slots'].items():
                    index=int(slot);base=0xccce8+index*0x170
                    for offset,key,encoding in fields:cpu.mem_write(base+offset,struct.pack('<'+encoding,actor[key]))
                    cpu.mem_write(base+0x56,bytes([actor['command_loadout']]));cpu.mem_write(base+0x15a,bytes([actor['entity_flags']]));cpu.mem_write(base+0x15c,bytes([actor['stop_ticks']]+list(actor['status_timers'].values())))
                    cpu.mem_write(0xd2dcc+index,bytes([actor['filled']]));cpu.mem_write(0xd32a1+index*8,bytes([actor['mounted']]))
                    for offset,key in ((4,'row'),(5,'member'),(8,'mounted')):cpu.mem_write(0xc3eb0+index*0x1c+offset,bytes([actor[key]]))
                    for i in range(38):cpu.mem_write(0xccce8+0x1058+index*0x5f0+i*40,struct.pack('<H',1))
                for row,formation in state['battle_formations'].items():cpu.mem_write(0xd301c+int(row)*4,bytes([formation['count'],formation['member_mask']]))
                repeats=2 if mask==1 and identifier in (1,5,10,19) and scenario=='ordinary' else 1
                # Capture both phases before replaying the native requests. The
                # source quantity branch and resource override run unmodified.
                cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.emu_stop(),begin=0x8008bab0,end=0x8008bab0)
                for repeat in range(repeats):
                    for address,args in ((0x80085350,()),(0x80085388,()),(0x80085c48,(0,mask,identifier)),(0x8008ba14,(0,0x800d2c9e))):
                        for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2),args):cpu.reg_write(register,value)
                        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(address,0x801ff000,count=30000)
                        assert cpu.reg_read(UC_MIPS_REG_PC)==(0x8008bab0 if address==0x8008ba14 else 0x801ff000),(identifier,scenario,mask,hex(address),hex(cpu.reg_read(UC_MIPS_REG_PC)))
                expected=[]
                for slot in range(11):
                    base=0xccce8+slot*0x170;owner=['actors',str(slot)] if slot<3 else ['battle_slots',str(slot)]
                    for offset,key,encoding in fields:expected.append(dict(path=owner+[key],value=struct.unpack('<'+encoding,cpu.mem_read(base+offset,struct.calcsize(encoding)))[0]))
                    expected += [dict(path=owner+['stop_ticks'],value=cpu.mem_read(base+0x15c,1)[0])]+[dict(path=owner+['status_timers',str(i)],value=value) for i,value in enumerate(cpu.mem_read(base+0x15d,13))]
                    expected += [dict(path=['battle','damage',str(slot),'type'],value=struct.unpack('<b',cpu.mem_read(0xd2c88+slot,1))[0]),dict(path=['battle','damage',str(slot),'amount'],value=struct.unpack('<I',cpu.mem_read(0xd2c54+slot*4,4))[0]),dict(path=['battle','hp_changed',str(slot)],value=cpu.mem_read(0x1102eb+slot,1)[0])]
                    if slot<3:
                        expected += [dict(path=['battle','ability_targets',str(slot),str(i)],value=struct.unpack('<H',cpu.mem_read(0xccce8+0x1058+slot*0x5f0+i*40,2))[0]) for i in range(38)]
                for row in range(32):
                    expected += [dict(path=['battle_formations',str(row),'count'],value=cpu.mem_read(0xd301c+row*4,1)[0]),dict(path=['battle_formations',str(row),'member_mask'],value=cpu.mem_read(0xd301d+row*4,1)[0])]
                after_quantity=cpu.mem_read(0xd2cb1,1)[0];after_identity=cpu.mem_read(0xd2ce1,1)[0]
                expected += [dict(path=['inventory','46'],value=3),dict(path=['inventory_slots','0','1'],value=46),dict(path=['battle','items','inventory','order','0'],value=46),dict(path=['inventory',str(identifier)],value=after_quantity),dict(path=['inventory_slots','0','2'],value=identifier if after_identity else -1),dict(path=['battle','items','inventory','order','1'],value=after_identity),dict(path=['battle','items','inventory','count'],value=2 if after_identity else 1)]
                expected += [dict(path=['battle','items','result_mask'],value=struct.unpack('<H',cpu.mem_read(0xd2c9e,2))[0]),dict(path=['battle','items','message'],value=cpu.mem_read(0xd2caf,1)[0]),dict(path=['battle','items','batch','effect_id'],value=struct.unpack('<H',cpu.mem_read(0xd2c98,2))[0])]
                expected += [dict(path=['battle','items','batch','completed'],value=repeats),dict(path=['battle','items','consume_completed'],value=repeats),dict(path=['battle','damage_completed'],value=repeats),dict(path=['battle','items','batch','stage'],value='ready'),dict(path=['battle','items','batch','failed'],value=False),dict(path=['battle','heal_base_stats'],value=False),dict(path=['battle','damage_result_mask'],value=struct.unpack('<H',cpu.mem_read(0xc48e8,2))[0])]
                state['actors']={str(slot):state['battle_slots'][str(slot)] for slot in range(3)};state['character_stats']={str(slot):{'$ref':['actors',str(slot)]} for slot in range(3)}
                for slot in range(3):state['battle_slots'][str(slot)]={'$ref':['actors',str(slot)]}
                cases.append(dict(name=f'{name}.{scenario}.{mask}',catalog_id=name,world=state,actions={'field.test':{},'test.again':dict(effects=[dict(op='add',path=['battle','items','batch','requested'],value=1)])},dispatches=[dict(action='test.again')]*(repeats-1),expected=expected,ticks=4,configuration=dict(transition_budget=8192,reference_roots=[['actors','character_stats','battle_slots']])))
    for missing in ('quantity','membership'):
        package=BattleRulesCompiler.item_transaction(items[16:32],1);state=world()
        state['battle']['items']=copy.deepcopy(consume['initial_world']['battle']['items']);state['battle']['items'].update(copy.deepcopy(package['initial_world']['battle']['items']))
        state['battle']['items']['item']=1;state['battle']['items']['batch'].update(requested=1,mask=1)
        state['inventory']={'1':0 if missing=='quantity' else 2};state['inventory_slots']={'0':[-1]*150}
        if missing=='quantity':state['inventory_slots']['0'][2]=1
        state['battle']['damage']['0']=dict(type=9,amount=13)
        expected=[dict(path=['battle_slots','0','hp'],value=40),dict(path=['battle_slots','0','ep'],value=20),dict(path=['battle','items','batch','failed'],value=True),dict(path=['battle','items','batch','stage'],value='unavailable'),dict(path=['battle','items','batch','completed'],value=1),dict(path=['battle','items','consume_requested'],value=0),dict(path=['battle','items','requested'],value=0),dict(path=['battle','damage_request'],value=0),dict(path=['battle','damage','0','type'],value=9),dict(path=['battle','damage','0','amount'],value=13)]
        cases.append(dict(name='unavailable.'+missing,catalog_id='item.1',world=state,ticks=4,expected=expected,configuration=dict(transition_budget=8192,reference_roots=[['actors','character_stats','battle_slots']])))
    with tempfile.TemporaryDirectory(prefix='xeno-item-transaction-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs=catalogs,cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=240)
        assert result.returncode==0,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_ITEM_TRANSACTION_PASS cases={len(cases)} retail_batch=1 retail_consumption=1 retail_application=1 canonical_inventory=1 final_stack_view=1 repeated_request=1 gear_rejection=1 explicit_context=1')


if __name__=='__main__':main()
