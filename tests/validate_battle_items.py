"""Compare native item calculations against the owned retail item handler.

This checks recovery, cures, revival and timed buffs before the Item UI/turn linker.
Special items and playback remain separate work.
Original instructions execute only in this bounded offline reference.
"""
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
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_PC,UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from tests.validate_battle_rules import world,retail_apply


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 else root/'disc1.bin') as disc:
        overlay=unpack(disc.file(disc.dirs[1]+14));banks=RigAssetImporter.parts(disc.file(disc.dirs[12]+1));items=unpack(banks[2]);abilities={character:unpack(banks[4+character]) for character in (0,2)}
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    cases=[];catalogs={'candidate':[]}
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
    for slot in range(11):
        for occupied in (False,True):
            for hidden in (False,True):
                for mounted in (False,True):
                    for mask in (0,1,0x4000,0x8000,0xc001,0x100):
                        for revival in (False,True):
                            cpu.mem_write(0xd2dcc+slot,bytes([occupied]));cpu.mem_write(0xc3eb7+slot*0x1c,bytes([hidden]));cpu.mem_write(0xd32a1+slot*8,bytes([mounted]))
                            base=0xccce8+slot*0x170;cpu.mem_write(base+0x7c,struct.pack('<H',mask if not mounted else 0));cpu.mem_write(base+0x120,struct.pack('<H',mask if mounted else 0))
                            cpu.reg_write(UC_MIPS_REG_A0,slot);cpu.reg_write(UC_MIPS_REG_A1,int(revival));cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.emu_start(0x80084108,0x801ff000,count=100)
                            assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
                            accepted=bool(cpu.reg_read(UC_MIPS_REG_V0));state=world();state['seen']=False
                            state['battle_slots'][str(slot)].update(filled=occupied,hidden=hidden,mounted=mounted,status7c=mask if not mounted else 0,gear_status7c=mask if mounted else 0)
                            cases.append(dict(name=f'candidate.{slot}.{occupied}.{hidden}.{mounted}.{mask}.{revival}',catalog_id='candidate',world=state,action='test.target',actions={'test.target':dict(when=BattleRulesCompiler.ability_candidate(slot,revival),effects=[dict(op='set',path=['seen'],value=True)])},rejected=not accepted,expected=[dict(path=['seen'],value=True)]))
    targeting_cases=len(cases)
    restored_modes=(22,24,25,26,27,28,29,30,31,32)
    combined=bytearray(items[16:32]);struct.pack_into('<H',combined,10,0xffff)
    records=[(identifier,items[identifier*16:(identifier+1)*16]) for identifier in (*range(1,21),*range(25,33))]+[(1,bytes(combined))]
    for flags,mask in ((0x400,0x4000),(0x400,0x8000),(0x400,0x1000),(0xe00,0x8000),(0xe00,0x1800),(0x200,0xff00),(0x3900,0x100),(0x20,0),(0x10,0),(0x3808,0),(0xe08,0x4000)):
        synthetic=bytearray(items[19*16:20*16]);struct.pack_into('<HH',synthetic,10,flags,mask);records.append((19,bytes(synthetic)))
    for target in (0,2):
        for identifier,record in records:
            flags,mask=struct.unpack_from('<HH',record,10);timed=not flags&0xc000 and bool(flags&0xe00)
            name=f'item.{identifier}.{target}.flags.{flags:x}.mask.{mask:x}'
            flow=BattleRulesCompiler.item_effect(record,target,identifier,**(dict(attacker=0,modifier_target=3) if timed else {}))
            catalogs[name]=[flow];catalogs[name+'.apply']=[flow]+BattleRulesCompiler.damage_application()['catalog']
            for scenario in ('ordinary','boost','active_boost_only','convert','dead','citan','gear','full','small','wide','prior_mask','gear_convert','gear_citan','citan_inactive','foreign_mode')+ (('duration_caster','duration_recipient','tier_double','tier_half','tier_both','passive_attack','passive_defence','passive_both','amplified') if timed else ()):
                state=world();actor=state['battle_slots'][str(target)]
                for stats in state['battle_slots'].values():stats.update(stop_ticks=19,status_timers={str(i):i+20 for i in range(13)})
                if scenario in ('duration_caster','amplified'):state['battle_slots']['0']['status8a']|=0x2000
                if scenario in ('duration_recipient','amplified'):actor['status32']|=0x40
                if scenario in ('tier_double','tier_both','amplified'):state['battle_slots']['3']['status88']|=5
                if scenario in ('tier_half','tier_both'):state['battle_slots']['3']['status8a']|=10
                if scenario in ('passive_attack','passive_both'):actor['status8e']|=0xf000
                if scenario in ('passive_defence','passive_both'):actor['status8e']|=0xf00
                actor.update(entity_flags=0,status7e=0x4321,status7c=0x1640,status80=0x1530,status84=0x2134,status88=0x3124,status8c=0x1234,commands_enabled=0x5a7b)
                character=2 if scenario in ('citan','gear_citan','citan_inactive') else 0;actor['command_loadout']=character
                if scenario=='boost':actor['status86']|=0x80
                if scenario=='active_boost_only':actor['status84']|=0x80
                if scenario in ('convert','gear_convert'):actor['status36']|=0x8000
                if scenario=='dead':actor.update(hp=0,status7c=0xc640)
                if scenario in ('citan','gear_citan','foreign_mode'):actor['status88']|=0x400
                if scenario in ('gear','gear_convert','gear_citan'):actor.update(entity_flags=0x80,mounted=True)
                if scenario=='full':actor.update(hp=100,ep=60)
                if scenario=='small':actor.update(hp=0,max_hp=1,ep=0,max_ep=1,status7c=0x8000)
                if scenario=='wide':actor.update(hp=65500,max_hp=65535,ep=65500,max_ep=65535)
                modes={str(index):struct.unpack_from('<H',abilities[character],index*40)[0] for index in range(38)}
                if scenario in ('citan','gear_citan','citan_inactive','foreign_mode')+ (('duration_caster','duration_recipient','tier_double','tier_half','tier_both','passive_attack','passive_defence','passive_both','amplified') if timed else ()):
                    for index in restored_modes:modes[str(index)]=1
                state['battle'].update(items=dict(requested=1,completed=0,item=identifier,target=target,attacker=0,modifier_target=3,message=0x12,result_mask=0x42 if scenario=='prior_mask' else 0,revive_hp=0),ability_targets={str(target):modes})
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.mem_write(0xc3e04,b'\x00');cpu.mem_write(0xc3e34,struct.pack('<I',0x800ccce8+3*0x170));cpu.mem_write(0xc34b0,struct.pack('<I',0x800ccce8));cpu.mem_write(0xd2200,items[:0x300]);cpu.mem_write(0xd2200+identifier*16,record)
                for slot,stats in state['battle_slots'].items():
                    base=0xccce8+int(slot)*0x170
                    for offset,key in ((0x4c,'hp'),(0x4e,'max_hp'),(0x50,'ep'),(0x52,'max_ep'),(0x32,'status32'),(0x36,'status36'),(0x8a,'status8a'),(0x8e,'status8e'),(0x7a,'commands_enabled'),(0x7c,'status7c'),(0x7e,'status7e'),(0x80,'status80'),(0x84,'status84'),(0x86,'status86'),(0x88,'status88'),(0x8c,'status8c')):cpu.mem_write(base+offset,struct.pack('<H',stats.get(key,0)))
                    cpu.mem_write(base+0x15c,bytes([stats['stop_ticks']]+list(stats['status_timers'].values())));cpu.mem_write(base+0x56,bytes([stats['command_loadout']]));cpu.mem_write(base+0x15a,bytes([stats.get('entity_flags',0)]))
                for index,mode in modes.items():cpu.mem_write(0xccce8+0x1058+target*0x5f0+int(index)*40,struct.pack('<H',mode))
                cpu.mem_write(0xd2c88,b'\xff'*11);cpu.mem_write(0xd2caf,bytes([0x12]));cpu.mem_write(0xd2c9e,struct.pack('<H',state['battle']['items']['result_mask']))
                cpu.reg_write(UC_MIPS_REG_A0,target);cpu.reg_write(UC_MIPS_REG_A1,identifier);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
                cpu.emu_start(0x80098d2c,0x801ff000,count=10000)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000,(identifier,scenario,hex(cpu.reg_read(UC_MIPS_REG_PC)))
                expected=copy.deepcopy(state);out=expected['battle_slots'][str(target)];base=0xccce8+target*0x170
                for offset,key in ((0x4c,'hp'),(0x7a,'commands_enabled'),(0x7c,'status7c'),(0x7e,'status7e'),(0x80,'status80'),(0x84,'status84'),(0x86,'status86'),(0x88,'status88'),(0x8c,'status8c')):out[key]=struct.unpack('<H',cpu.mem_read(base+offset,2))[0]
                out['stop_ticks']=cpu.mem_read(base+0x15c,1)[0];out['status_timers']={str(i):value for i,value in enumerate(cpu.mem_read(base+0x15d,13))}
                expected['battle']['damage'][str(target)]=dict(type=struct.unpack('<b',cpu.mem_read(0xd2c88+target,1))[0],amount=struct.unpack('<I',cpu.mem_read(0xd2c54+target*4,4))[0])
                expected['battle']['items'].update(message=cpu.mem_read(0xd2caf,1)[0],result_mask=struct.unpack('<H',cpu.mem_read(0xd2c9e,2))[0])
                expected['battle']['ability_targets'][str(target)]={str(index):struct.unpack('<H',cpu.mem_read(0xccce8+0x1058+target*0x5f0+index*40,2))[0] for index in range(38)}
                for apply in (False,True):
                    final=retail_apply(overlay,dict(expected,battle=dict(expected['battle'],heal_base_stats=True))) if apply else expected
                    native=copy.deepcopy(state);native['actors']={str(target):native['battle_slots'][str(target)]};native['character_stats']={str(target):{'$ref':['actors',str(target)]}};native['battle_slots'][str(target)]={'$ref':['actors',str(target)]}
                    if apply:
                        native['battle']['heal_base_stats']=True
                        # A dispatcher requests application only after the item
                        # calculation completes, as the original does.
                        catalogs[name+'.apply'][0]=dict(flow,on_end=flow['on_end']+[dict(op='add',path=['battle','damage_request'],value=1)])
                    assertions=[dict(path=[owner,str(target),key],value=final['battle_slots'][str(target)][key]) for owner in ('battle_slots','actors','character_stats') for key in ('hp','ep','gear_hp','status7c','status7e','status80','status84','status86','status88','status8c','commands_enabled','stop_ticks')]
                    assertions += [dict(path=[owner,str(target),'status_timers',index],value=value) for owner in ('battle_slots','actors','character_stats') for index,value in expected['battle_slots'][str(target)]['status_timers'].items()]
                    assertions += [dict(path=['battle','damage',str(target),key],value=expected['battle']['damage'][str(target)][key]) for key in ('type','amount')]
                    assertions += [dict(path=['battle','items',key],value=expected['battle']['items'][key]) for key in ('message','result_mask')]
                    if apply:assertions += [dict(path=['battle','damage_result_mask'],value=final['battle']['damage_result_mask']),dict(path=['battle','hp_changed',str(target)],value=final['battle']['hp_changed'][str(target)])]
                    assertions += [dict(path=['battle','items','completed'],value=1),dict(path=['battle','ability_targets',str(target)],value=expected['battle']['ability_targets'][str(target)])]
                    cases.append(dict(name=f'{name}.{scenario}.apply.{apply}',catalog_id=name+('.apply' if apply else ''),world=native,expected=assertions,configuration=dict(reference_roots=[['actors','character_stats','battle_slots']]),ticks=2))
    calculator_cases=len(cases)-targeting_cases
    consumption=BattleRulesCompiler.item_consumption()
    catalogs['consume']=consumption['catalog']
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
    for quantity in (1,2,50,99):
        for mask in (0,1,0x42,0x8000,0x8004):
            for integer_id in (False,True):
                cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(0x6faf0,overlay)
                cpu.hook_add(UC_HOOK_CODE,lambda machine,*_:machine.emu_stop(),begin=0x8008ba80,end=0x8008ba80)
                cpu.mem_write(0xd2c9e,struct.pack('<H',mask));cpu.mem_write(0xc3d00,b'\x00');cpu.mem_write(0xd3670,b'\x00');cpu.mem_write(0xd2cb0,bytes([quantity]));cpu.mem_write(0xd2ce0,b'\x01')
                cpu.reg_write(UC_MIPS_REG_A1,0x800d2c9e);cpu.emu_start(0x8008ba14,0x801ff000,count=1000)
                assert cpu.reg_read(UC_MIPS_REG_PC)==0x8008ba80,(quantity,mask,hex(cpu.reg_read(UC_MIPS_REG_PC)))
                after=cpu.mem_read(0xd2cb0,1)[0];present=cpu.mem_read(0xd2ce0,1)[0]
                state=dict(inventory={'1':quantity,'2':4},inventory_slots={'0':[2,-1,1,-1]},battle=dict(items=dict(consumption['initial_world']['battle']['items'],requested=1,completed=1,item=1,result_mask=mask)))
                state['battle']['items']['consume_requested']=1
                actions={'field.test':dict(effects=[dict(op='math',path=['battle','items','item'],operator='bit_and',value=255,bits=8,signed=False)]) if integer_id else {}}
                cases.append(dict(name=f'consume.{quantity}.{mask}.{integer_id}',catalog_id='consume',actions=actions,world=state,ticks=5,dispatches=[dict(action='field.test')],expected=[dict(path=['inventory','1'],value=after),dict(path=['inventory','2'],value=4),dict(path=['inventory_slots','0'],value=[2,-1,1 if present else -1,-1]),dict(path=['battle','items','consume_completed'],value=1),dict(path=['battle','items','consume_failed'],value=False)]))
    for name,quantity,membership,calculated in (('empty',0,True,True),('missing_slot',1,False,True),('calculation_pending',1,True,False)):
        state=dict(inventory={'1':quantity},inventory_slots={'0':[1 if membership else -1,-1]},battle=dict(items=dict(consumption['initial_world']['battle']['items'],requested=1,completed=int(calculated),item=1,result_mask=0)))
        state['battle']['items']['consume_requested']=1
        cases.append(dict(name='consume_'+name,catalog_id='consume',world=state,ticks=3,expected=[dict(path=['inventory','1'],value=quantity),dict(path=['inventory_slots','0'],value=[1 if membership else -1,-1]),dict(path=['battle','items','consume_completed'],value=int(calculated)),dict(path=['battle','items','consume_failed'],value=calculated)]))
    consumption_cases=len(cases)-targeting_cases-calculator_cases
    with tempfile.TemporaryDirectory(prefix='xeno-item-rules-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalogs=catalogs,cases=cases)))
        result=subprocess.run([os.environ.get('GODOT_BIN','godot-dotnet'),'--headless','--audio-driver','Dummy','--path',str(root),'res://tests/validate_field_values.tscn','--','--cases='+str(path)],capture_output=True,text=True,timeout=180)
        assert result.returncode==0,result.stdout+result.stderr
        print(result.stdout.strip())
    print(f'XENO_ITEM_RULES_PASS cases={len(cases)} targeting_cases={targeting_cases} consumption_cases={consumption_cases} retail_consumption=1 retail_targeting=1 retail_calculator=1 retail_resource_application=1 canonical_actor=1 recovery=1 cure=1 revive=1 timed_buffs=1 protections=1 status_bank_clears=1 passive_element_families=1 ability_modes=1')


if __name__=='__main__':main()
