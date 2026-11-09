"""Compare native physical-damage graphs to the owned US calculation routine."""
import copy
import hashlib
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.battle_assets import BattleAssetImporter
from tests.validate_battle_rules import world,apply_reference,retail_apply


def battle_world():
    state=world()
    for actor in state['battle_slots'].values():
        actor.update(ether=10,ether_defence=7,attack=21,defence=11,armour=3,hit=85,evade=10,command_loadout=0,entity_flags=0,status32=0,status34=0,status38=0,status80=0,status84=0,status86=0,status8c=0,status8e=0)
        actor.update({f'power_trait{i}':0 for i in range(4)})
    return state


def retail_physical(overlay,record,state,attacker,target,*,post=False,handler=0x80094ee4):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_PC
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    def write(address,data):cpu.mem_write(address&0x1fffffff,data)
    def number(address,value,fmt='I'):write(address,struct.pack('<'+fmt,value & (0xffffffff if fmt=='I' else 65535 if fmt=='H' else 255)))
    def read(address,size):return cpu.mem_read(address&0x1fffffff,size)
    write(0x8006faf0,overlay);number(0x800c3dfc,0x80100000);write(0x80100000,record)
    fields=[(int(key[6:],16),key,'H') for key in ('status32','status34','status38','status7c','status80','status84','status86','status88','status8a','status8c','status8e')]
    fields += [(offset,key,fmt) for offset,key,fmt in ((0x5b,'ether','B'),(0x5c,'ether_defence','B'),(0x60,'special_accuracy','B'),(0x4c,'hp','H'),(0x4e,'max_hp','H'),(0x56,'command_loadout','B'),(0x58,'attack','B'),(0x59,'defence','B'),(0x2d,'armour','B'),(0x5e,'hit','B'),(0x5f,'evade','B'),(0x15a,'entity_flags','B'),(0x36,'status36','H'),(0x3a,'kill_tracker','H'),(0x7a,'commands_enabled','H'))]
    fields += [(4+i*8,f'power_trait{i}','B') for i in range(4)]
    for i in range(11):
        for offset,key,fmt in fields:
            number(0x800ccce8+i*0x170+offset,state['battle_slots'][str(i)][key],fmt)
        number(0x800ccce8+i*0x170+0x15a,state['battle_slots'][str(i)]['entity_flags'] | (0x80 if state['battle_slots'][str(i)]['mounted'] else 0),'B')
        for key,(offset,encoding) in XenogearsDisc.GEAR_STATS.items():
            number(0x800ccce8+i*0x170+0xa4+offset,state['battle_slots'][str(i)].get(key,0),encoding)
        number(0x800c3aa4+i*2,state['battle_slots'][str(i)]['commands_default'],'H')
    number(0x800c3e00,0x800ccce8+attacker*0x170);number(0x800c3e34,0x800ccce8+target*0x170)
    number(0x800d2d6c,0x800ccce8+attacker*0x170+0xa4);number(0x800d2dc8,0x800ccce8+target*0x170+0xa4)
    number(0x800c3e04,attacker,'B');number(0x800c3e50,target,'B');number(0x800c34b0,0x800ccce8)
    write(0x800d2c88,b'\xff'*11);write(0x800d2c54,bytes(44));number(0x800d2dc4,0,'B')
    seed=state['random_seed']
    def random(machine,address,size,context):
        nonlocal seed
        seed=(seed*1103515245+12345)&0xffffffff
        machine.reg_write(UC_MIPS_REG_V0,(seed>>16)&32767);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,random,begin=0x8003fa38,end=0x8003fa38)
    cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    cpu.emu_start(handler,0x801ff000,count=20000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    if post:
        cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
        cpu.emu_start(0x800946f4,0x801ff000,count=20000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    result=copy.deepcopy(state);result['random_seed']=seed
    kinds=struct.unpack('<11b',read(0x800d2c88,11));amounts=struct.unpack('<11I',read(0x800d2c54,44))
    result['battle']['damage']={str(i):dict(type=kinds[i],amount=amounts[i]) for i in range(11)}
    for slot in range(11):
        for offset,key in ((0x4e,'max_hp'),(0x80,'status80'),(0x7c,'status7c'),(0x7a,'commands_enabled'),(0x3a,'kill_tracker')):
            result['battle_slots'][str(slot)][key]=struct.unpack('<H',read(0x800ccce8+slot*0x170+offset,2))[0]
        result['battle_slots'][str(slot)]['gear_max_hp']=struct.unpack('<I',read(0x800ccce8+slot*0x170+0xa4+0x64,4))[0]
    if handler==0x800957d8:
        result['battle']['recovery_mask']=struct.unpack('<H',read(0x800d2c9e,2))[0]
        for field in ('status84','status88','status8c'):
            result['battle_slots'][str(target)][field]=struct.unpack('<H',read(0x800ccce8+target*0x170+int(field[6:],16),2))[0]
    return result


def main():
    cases=[];application=BattleRulesCompiler.damage_application()['catalog']
    def add(name,record,state,expected,actor=3,target=0,index=1,catalog=None,completed=True,post=False):
        state['battle'].update(attack_request=1,attack_completed=0,attack_actor=actor,attack_target=target,attack_id=index)
        if post:
            state['battle']['calculation_completed']=0
            core=BattleRulesCompiler.physical(record,actor,target,index)
            core['when']['all'][0]['value_path']=['battle','calculation_completed']
            core['on_end']=[dict(op='copy',path=['battle','calculation_completed'],value_path=['battle','attack_request'])]
            catalog=[core,BattleRulesCompiler.post_attack(record,actor,target,index)]+application
        result=apply_reference(expected)
        assertions=[dict(path=['random_seed'],value=result['random_seed'])]
        for i in range(11):
            for field in ('type','amount'):assertions.append(dict(path=['battle','damage',str(i),field],value=result['battle']['damage'][str(i)][field]))
            for field in ('hp','max_hp','gear_max_hp','gear_hp','status7c','status80','commands_enabled','kill_tracker'):assertions.append(dict(path=['battle_slots',str(i),field],value=result['battle_slots'][str(i)][field]))
        assertions += [dict(path=['battle',key],value=int(completed)) for key in ('attack_completed','damage_completed')]
        cases.append(dict(name=name,world=copy.deepcopy(state),catalog=catalog or [BattleRulesCompiler.physical(record,actor,target,index)]+application,configuration=dict(transition_budget=1024),expected=assertions))
    # Minimal synthetic case has two hit rolls and one variance roll. Seed0
    # produces full hit and base damage floor((4*21-3*14)*5/20)=10, plus1.
    record=bytearray(40);record[0x11]=5;state=battle_world();expected=copy.deepcopy(state)
    seed=0
    for _ in range(3):seed=(seed*1103515245+12345)&0xffffffff
    expected['random_seed']=seed;expected['battle']['damage']['0']=dict(type=0,amount=11)
    add('synthetic_basic',bytes(record),state,expected)
    for name,slot,field,value in (('special_class4','3','command_loadout',4),('special_class7','3','command_loadout',7)):
        state=battle_world();state['battle_slots'][slot][field]=value
        add(name,bytes(record),state,copy.deepcopy(state),completed=False)
    record=bytearray(40);record[0x11]=20;state=battle_world();state['battle_slots']['0']['status80']=0x1000
    expected=copy.deepcopy(state);expected['random_seed']=12345;expected['battle']['damage']['0']=dict(type=0,amount=42);expected['battle_slots']['0']['status80']=0
    add('synthetic_post_wake',bytes(record),state,expected,post=True)
    record=bytearray(40);record[0x11]=5;state=battle_world();state['battle_slots']['3']['hp']=11
    expected=copy.deepcopy(state);expected['random_seed']=2802067423;expected['battle']['damage']['3']=dict(type=0,amount=11);expected['battle_slots']['0']['kill_tracker']=1
    add('synthetic_post_exact',bytes(record),state,expected,actor=0,target=3,index=0,post=True)
    if '--owned-disc' in sys.argv:
        with XenogearsDisc(next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--disc=')),Path(__file__).resolve().parents[1]/'disc1.bin')) as disc:
            overlay=unpack(disc.file(disc.dirs[1]+14));assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
            banks=RigAssetImporter.parts(disc.file(disc.dirs[12]+1));records=unpack(banks[3]);fei_records=unpack(banks[4]);citan_records=unpack(banks[6])
            gear_records=unpack(banks[16]);kernel=disc.file(disc.dirs[16]+1)
            burning=BattleAssetImporter(disc,2,2).battle_state([0],mounted_party=(0,))['battle_slots']
            installed=BattleRulesCompiler.from_disc(disc,15,5,party=[0]);paired=BattleRulesCompiler.from_disc(disc,15,5,party=[0,2])
        for mounted,bank,index in ((False,fei_records,22),(True,gear_records,21)):
            record=bank[index*40:(index+1)*40]
            assert record[0xa:0xc]==bytes.fromhex('0181')
            for target_mounted in (False,True):
                for seed in (0,1,17,63):
                    state=battle_world();state['random_seed']=seed;state['battle_slots']['0']['mounted']=mounted;state['battle_slots']['3']['mounted']=target_mounted
                    state['battle_slots']['0'].update(ether=12,gear_ether=9);state['battle_slots']['3'].update(ether_defence=8,gear_armour=55,gear_ether_defence=8)
                    add(f'guided_shot_{mounted}_{target_mounted}_{seed}',record,state,retail_physical(overlay,record,state,0,3,post=True),actor=0,target=3,index=index,post=True)
        record=records[13*40:14*40]
        for mounted in (False,True):
            for seed in (0,1,17,63):
                for variant,changes in (
                    ('plain',{}),('ether_boost',{'a.status88':0xa000}),('ether_lowered',{'a.status80':0x400}),
                    ('ether_guard',{'t.status88':0x4000}),('weak',{'t.status38':1}),('very_weak',{'t.status38':0x41}),
                    ('resistance',{'t.status8c':0x100}),('double_resistance',{'t.status8c':0x106}),('absorb',{'t.status8c':0x10e}),
                    ('immune',{'t.status34':0x4000}),('guarded',{'t.status84':0x100}),('post_wake',{'t.status80':0x3000}),('reflect',{'t.status32':0xa0})):
                    state=battle_world();state['random_seed']=seed;state['battle_slots']['0']['mounted']=mounted
                    for path,value in changes.items():
                        side,field=path.split('.');state['battle_slots']['3' if side=='a' else '0'][field]=value
                    add(f'desert_ether_{mounted}_{seed}_{variant}',record,state,retail_physical(overlay,record,state,3,0,post=True),index=13,post=True)
        recovery=records[64*40:65*40];assert BattleRulesCompiler.attack_record(recovery)==dict(operation='recovery',power=1)
        for mounted in (False,True):
            for loadout in (0,2):
                for maximum in (1,99,65000):
                    for power in (1,10,255):
                        record=bytearray(recovery);record[0x11]=power;state=battle_world()
                        state['battle_slots']['0'].update(mounted=mounted,command_loadout=loadout,max_hp=maximum,status7c=0x8000,status80=0x1234,status84=0x5678,status88=0x9abc,status8c=0xdef0)
                        expected=retail_physical(overlay,bytes(record),state,3,0,handler=0x800957d8)
                        assert expected['battle']['recovery_mask']==1
                        catalog=[dict(id='battle.rules.physical.3.0.64',parameters=dict(operation='Recovery',power=power,hit_modifier=0,party=False))]
                        add(f'recovery_{mounted}_{loadout}_{maximum}_{power}',bytes(record),state,expected,index=64,catalog=catalog)
                        cases[-1]['expected'] += [dict(path=['battle_slots','0',field],value=expected['battle_slots']['0'][field]) for field in ('status84','status88','status8c')]+[dict(path=['battle','recovery_mask'],value=1)]
        for kind,index,handler in (('healing',69,0x80095690),('resource_damage',30,0x80096018)):
            record=records[index*40:(index+1)*40]
            decoded=BattleRulesCompiler.attack_record(record)
            for mounted in (False,True):
                for ether in (0,10,127,255):
                    for traits in (0,0x100,0x200,0x300):
                        for seed in (0,1,31):
                            state=battle_world();state['random_seed']=seed
                            state['battle_slots']['3'].update(ether=ether,status8a=0x2000,special_accuracy=35)
                            state['battle_slots']['0'].update(mounted=mounted,status8c=traits,max_hp=65000,gear_max_hp=99999)
                            parameters=dict(decoded,operation='Healing' if kind=='healing' else 'ResourceDamage',party=False,hit_modifier=0)
                            catalog=[dict(id='battle.rules.physical.3.0.'+str(index),parameters=parameters)]
                            expected=retail_physical(overlay,record,state,3,0,handler=handler)
                            add(f'{kind}_{int(mounted)}_{ether}_{traits}_{seed}',record,state,expected,index=index,catalog=catalog)
        for mounted in (False,True):
            for seed in (0,1,7,31):
                for status in (0,0x2000):
                    record=bytes.fromhex('00000000000000000000001000000000001400000000000000000000000000000200000000000000')
                    state=battle_world();state['random_seed']=seed;state['battle_slots']['0'].update(mounted=mounted,status7c=status)
                    add(f'cave_forced_miss_{mounted}_{seed}_{status}',record,state,retail_physical(overlay,record,state,3,0,post=True),post=True)
                for divisor in (1,2,3,255):
                    record=bytearray(40);record[0x16]=4;record[0x11]=divisor;record=bytes(record)
                    decoded=BattleRulesCompiler.attack_record(record);state=battle_world();state['random_seed']=seed
                    state['battle_slots']['3']['special_accuracy']=60;state['battle_slots']['0'].update(mounted=mounted,hp=399,gear_hp=75001)
                    catalog=[dict(id='battle.rules.physical.3.0.1',parameters=dict(decoded,operation='ResourceDamage',party=False,hit_modifier=0))]
                    expected=retail_physical(overlay,record,state,3,0,handler=0x80096018)
                    native_application=retail_apply(overlay,expected);reference_application=apply_reference(expected)
                    assert native_application['battle_slots']['0']['gear_hp']==reference_application['battle_slots']['0']['gear_hp']
                    add(f'cave_resource_damage_{mounted}_{seed}_{divisor}',record,state,expected,catalog=catalog)
        for mounted in (False,True):
            for power in (0,1,4,255):
                for maximum in (1800,99999,0xffffffff):
                    record=bytearray(40);record[0x16]=7;record[0x11]=power;record=bytes(record)
                    decoded=BattleRulesCompiler.attack_record(record);state=battle_world();state['battle_slots']['0'].update(mounted=mounted,gear_hp=100,gear_max_hp=maximum)
                    catalog=[dict(id='battle.rules.physical.3.0.1',parameters=dict(decoded,operation='GearRepair',party=False,hit_modifier=0))]
                    add(f'cave_gear_repair_{mounted}_{power}_{maximum}',record,state,retail_physical(overlay,record,state,3,0,handler=0x8009bd94),catalog=catalog)
        for index in range(7):
            record=gear_records[index*40:(index+1)*40]
            for actor,target in ((0,3),(3,0)):
                for mounted_a,mounted_t in ((True,True),(True,False),(False,True)):
                    for seed in (0,1,7,31):
                        for variant,changes in (('plain',{}),('boost',{'a.gear_status80':0x1000}),('pilot_desperation',{'a.status84':0x2400,'a.hp':1}),('dead_traits',{'t.status32':7}),('element',{'a.gear_status84':0x1000,'t.status38':0x41}),('gear_resist',{'a.gear_status84':0x1000,'t.gear_status86':0x106})):
                            state=battle_world();state['random_seed']=seed
                            for slot,gear_id,mounted in ((actor,0,mounted_a),(target,2,mounted_t)):
                                entity=state['battle_slots'][str(slot)];entity['mounted']=mounted
                                entity.update({key:struct.unpack_from('<'+encoding,kernel,0x978+gear_id*0xa4+offset)[0] for key,(offset,encoding) in XenogearsDisc.GEAR_STATS.items()})
                            state['battle_slots']['2']['status7c']=0x8000
                            for path,value in changes.items():
                                who,field=path.split('.');state['battle_slots'][str(actor if who=='a' else target)][field]=value
                            expected=retail_physical(overlay,record,state,actor,target)
                            add(f'gear_{index}_{actor}_{int(mounted_a)}{int(mounted_t)}_{seed}_{variant}',record,state,expected,actor=actor,target=target,index=index)
        # Source-address oracle also checks component selection and post-hit handling.
        for mask in (0x80,0x40,0x20,0x10,0xf0):
            for enhanced in (False,True):
                for mounted_target in (False,True):
                    record=bytearray(gear_records[:40]);record[0x10]=mask;record=bytes(record)
                    state=battle_world();actor=state['battle_slots']['0'];actor.update(power_trait0=3,power_trait1=7,power_trait2=11,power_trait3=13,status8c=int(enhanced))
                    state['battle_slots']['3'].update(mounted=mounted_target,gear_armour=30)
                    add(f'foot_components_{mask}_{int(enhanced)}_{int(mounted_target)}',record,state,retail_physical(overlay,record,state,0,3),actor=0,target=3,index=0)
        for mask in (0x80,0x40,0x20,0xe0):
            for enhanced in (False,True):
                record=bytearray(gear_records[:40]);record[0x10]=mask;record=bytes(record)
                state=battle_world();actor=state['battle_slots']['0'];actor.update(mounted=True,gear_engine_output=4,gear_power_scale=10,gear_power_trait0=3,gear_power_trait1=7,gear_power_trait2=11,status8c=int(enhanced))
                add(f'gear_components_{mask}_{int(enhanced)}',record,state,retail_physical(overlay,record,state,0,3),actor=0,target=3,index=0)
        for index in range(7):
            record=gear_records[index*40:(index+1)*40]
            for actor,target in ((0,3),(3,0)):
                state=battle_world()
                for slot in (actor,target):
                    state['battle_slots'][str(slot)].update(mounted=True,gear_engine_output=4,gear_power_scale=10,gear_armour=30,gear_status84=0,gear_status86=0)
                add(f'gear_post_{index}_{actor}',record,state,retail_physical(overlay,record,state,actor,target,post=True),actor=actor,target=target,index=index,post=True)
        for bonus in (1,2,10,127,255):
            record=gear_records[:40];state=battle_world()
            for slot in (0,3):state['battle_slots'][str(slot)].update(mounted=True,gear_engine_output=4,gear_power_scale=10,gear_power_bonus=bonus,gear_armour=30,gear_armour_bonus=bonus,gear_accuracy_bonus=bonus,gear_ether_defence=20,gear_ether_defence_bonus=bonus)
            add(f'gear_equipment_modifiers_{bonus}',record,state,retail_physical(overlay,record,state,0,3),actor=0,target=3,index=0)
        for index in (51,52):
            record=records[index*40:(index+1)*40]
            for seed in range(16):
                state=battle_world();state['random_seed']=seed
                for slot in (0,4):state['battle_slots'][str(slot)].update(burning[str(slot)])
                add(f'burning_enemy_{index}_{seed}',record,state,retail_physical(overlay,record,state,4,0,post=True),actor=4,target=0,index=index,post=True)
        variants=[('plain',{}),('blind',{'a.status7c':0x400}),('hit_boost',{'a.status84':0x1000}),('avoid',{'t.status86':0x800}),('guard',{'t.entity_flags':1}),('immune',{'t.status34':0x8000}),('barrier',{'t.status84':0x100}),('paralysis',{'t.status7c':0x2000}),('guaranteed',{'t.status80':0x1000}),('evade',{'t.status84':0x20}),('guard_status',{'t.status86':0x40}),('attack_up',{'a.status84':0x2000}),('attack_down',{'a.status7c':0x200}),('desperation',{'a.status86':0x400}),('power_buffs',{'a.status88':15,'t.status8a':15}),('breaks',{'a.status80':0x80,'t.status80':0x40}),('trait_power',{'a.status32':16,'t.status32':16}),('element_weak',{'a.status8c':0x1000,'t.status38':1}),('element_strong_weak',{'a.status8c':0x1000,'t.status38':0x41}),('element_resist',{'a.status8c':0x1000,'t.status8e':0x102}),('element_absorb',{'a.status8c':0x1000,'t.status8e':0x10e}),('element_opposite',{'a.status8c':0x1000,'t.status8e':0x200}),('class_bonus',{'a.command_loadout':10}),('dead_traits',{'t.status32':7,'party_dead':1})]
        for index in (1,2,3):
            record=records[index*40:(index+1)*40]
            for seed in (0,1,2,3,7,11,17,31):
                for variant,changes in variants:
                    state=battle_world();state['random_seed']=seed
                    for path,value in changes.items():
                        if path=='party_dead':state['battle_slots']['2']['status7c']=0x8000
                        else:
                            who,field=path.split('.');state['battle_slots']['3' if who=='a' else '0'][field]=value
                    expected=retail_physical(overlay,record,state,3,0)
                    add(f'retail_{index}_{seed}_{variant}',record,state,expected,index=index)
        for index in range(7):
            record=fei_records[index*40:(index+1)*40]
            for seed in (0,7,31):
                for loadout in (0,10):
                    state=battle_world();state['random_seed']=seed;state['battle_slots']['0']['command_loadout']=loadout
                    add(f'fei_{index}_{seed}_{loadout}',record,state,retail_physical(overlay,record,state,0,3),actor=0,target=3,index=index)
        for index in range(7):
            record=citan_records[index*40:(index+1)*40]
            for seed in (0,7,31):
                state=battle_world();state['random_seed']=seed;state['battle_slots']['1']['command_loadout']=2
                add(f'citan_{index}_{seed}',record,state,retail_physical(overlay,record,state,1,3),actor=1,target=3,index=index)
                if seed==0:
                    state.update(copy.deepcopy(paired['initial_world']))
                    add(f'installed_citan_{index}',record,state,retail_physical(overlay,record,state,1,3,post=True),actor=1,target=3,index=index,catalog=paired['catalog'])
        record=records[3*40:4*40]
        for label,changes in (('minimum',{'t.defence':255,'t.armour':255}),('low_damage',{'a.attack':12,'t.defence':14,'t.armour':0}),('cap',{'a.attack':255,'a.hp':1,'a.status84':0x400,'a.status88':10,'a.status8c':0x1000,'a.status32':16,'t.defence':0,'t.armour':0,'t.status38':0x41})):
            state=battle_world()
            for path,value in changes.items():
                who,field=path.split('.');state['battle_slots']['3' if who=='a' else '0'][field]=value
            add(label,record,state,retail_physical(overlay,record,state,3,0),index=3)
        for actor,target in ((3,0),(0,3)):
            record=records[3*40:4*40] if actor==3 else fei_records[:40]
            for seed in (0,1,7,31):
                for label,changes in (('wake',{'status80':0x1000}),('status_roll',{'status80':0x3000}),('trait80',{'status32':0x80}),('reflection',{'status32':0x20}),('polarity',{'status36':0x8000}),('double_heal',{'status36':0x8000,'status86':0x80}),('commands',{'status7c':2,'commands_default':123}),('formation',{'command_loadout':3,'hp':1})):
                    state=battle_world();state['random_seed']=seed;state['battle_slots'][str(target)].update(changes)
                    state['battle_slots']['5']['status80']=0x20
                    add(f'post_{actor}_{seed}_{label}',record,state,retail_physical(overlay,record,state,actor,target,post=True),actor=actor,target=target,index=3 if actor==3 else 0,post=True)
        for tracker in (0,65000,65535):
            state=battle_world();state['battle_slots']['3']['hp']=11;state['battle_slots']['0']['kill_tracker']=tracker;record=fei_records[:40]
            add(f'post_exact_{tracker}',record,state,retail_physical(overlay,record,state,0,3,post=True),actor=0,target=3,index=0,post=True)
        for actor,target,index,record in ((3,0,1,records[40:80]),(0,3,0,fei_records[:40])):
            state=battle_world();state.update(copy.deepcopy(installed['initial_world']))
            add(f'installed_{actor}_{index}',record,state,retail_physical(overlay,record,state,actor,target,post=True),actor=actor,target=target,index=index,catalog=installed['catalog'])
        assert installed['source']['pending_damage_kinds']==[] and not installed['source']['pending_post_attack_rules'] and installed['source']['pending_reaction_and_end_turn_host']
    prefix=next((arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--case-prefix=')),'')
    if prefix:cases=[case for case in cases if case['name'].startswith(prefix)]
    assert cases,'No matching physical-damage cases.'
    catalogs={};identifiers={}
    for case in cases:
        catalog=case.pop('catalog');digest=hashlib.sha256(json.dumps(catalog,sort_keys=True).encode()).hexdigest()
        if digest not in identifiers:
            identifiers[digest]=str(len(catalogs));catalogs[identifiers[digest]]=catalog
        case['catalog_id']=identifiers[digest]
    export=next((arg.split('=',1)[1] for arg in sys.argv if arg.startswith('--export-cases=')),None)
    if export:
        Path(export).write_text(json.dumps(dict(catalogs=catalogs,cases=cases)))
        print(f'XENO_PHYSICAL_CASES_EXPORTED cases={len(cases)} retail_handler={int("--owned-disc" in sys.argv)}')
        return
    with tempfile.TemporaryDirectory(prefix='xeno-physical-damage-') as temporary:
        path=Path(temporary)/'physical-cases.json';path.write_text(json.dumps(dict(catalogs=catalogs,cases=cases)))
        result=subprocess.run(['dotnet','run','--project',str(Path(__file__).resolve().parents[1]/'tests/domain/XenoDomainContracts.csproj'),'--',str(path)],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_TYPED_PHYSICAL_PASS' in result.stdout,result.stdout+result.stderr
        for line in result.stdout.splitlines():
            if line.startswith('XENO_TYPED_PHYSICAL_PASS'):print(line)
        print(f'XENO_PHYSICAL_DAMAGE_PASS cases={len(cases)} retail_handler={int("--owned-disc" in sys.argv)}')


if __name__=='__main__':main()
