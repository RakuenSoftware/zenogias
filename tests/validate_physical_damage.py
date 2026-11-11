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
        actor.update(weapon_trait0=0,weapon_trait2=0,weapon_trait3=0)
    return state


def retail_physical(overlay,record,state,attacker,target,*,post=False,handler=None,record_index=20):
    """Run the retail result handler the dispatcher at 80094230 would select.

    A mounted attacker's kind-0 record goes to the Gear handler 8009cbc4 with the
    driver's weapon rider, level/post routine 8009c4b4 and 8009cb68; party Gear
    records carry the part bonuses folded by the battle initializer 80097d5c.
    """
    gear_driver=handler is None and state['battle_slots'][str(attacker)]['mounted']
    if handler is None:handler=struct.unpack_from('<I',overlay,0x800c34dc-0x8006faf0+record[0x16]*4)[0] if gear_driver else 0x80094ee4
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_PC
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    def write(address,data):cpu.mem_write(address&0x1fffffff,data)
    def number(address,value,fmt='I'):write(address,struct.pack('<'+fmt,value & (0xffffffff if fmt=='I' else 65535 if fmt=='H' else 255)))
    def read(address,size):return cpu.mem_read(address&0x1fffffff,size)
    write(0x8006faf0,overlay);number(0x800c3dfc,0x80100000);write(0x80100000,record)
    fields=[(int(key[6:],16),key,'H') for key in ('status32','status34','status38','status7c','status80','status84','status86','status88','status8a','status8c','status8e')]
    fields += [(offset,key,fmt) for offset,key,fmt in ((0x5b,'ether','B'),(0x5c,'ether_defence','B'),(0x60,'special_accuracy','B'),(0x4c,'hp','H'),(0x4e,'max_hp','H'),(0x50,'ep','H'),(0x56,'command_loadout','B'),(0x58,'attack','B'),(0x59,'defence','B'),(0x2d,'armour','B'),(0x5e,'hit','B'),(0x5f,'evade','B'),(0x15a,'entity_flags','B'),(0x36,'status36','H'),(0x3a,'kill_tracker','H'),(0x7a,'commands_enabled','H'))]
    fields += [(4+i*8,f'power_trait{i}','B') for i in range(4)]
    # The weapon status selector 80095b44 reads (entity +00 mask, +02 accuracy, +03 group).
    fields += [(0,'weapon_trait0','H'),(2,'weapon_trait2','B'),(3,'weapon_trait3','B')]
    for i in range(11):
        for offset,key,fmt in fields:
            number(0x800ccce8+i*0x170+offset,state['battle_slots'][str(i)][key],fmt)
        number(0x800ccce8+i*0x170+0x15a,state['battle_slots'][str(i)]['entity_flags'] | (0x80 if state['battle_slots'][str(i)]['mounted'] else 0),'B')
        for key,(offset,encoding) in XenogearsDisc.GEAR_STATS.items():
            number(0x800ccce8+i*0x170+0xa4+offset,state['battle_slots'][str(i)].get(key,0),encoding)
        number(0x800ccce8+i*0x170+0xa4+0x99,state['battle_slots'][str(i)].get('gear_defence_loss',0),'B')
        if i<3:
            # Retail 80097d5c folds a party Gear's part bonuses into its encounter record; +3f becomes +74 + +56
            # (80098460..800984ac). A case without +74 gives its power scale as the Gear's +74.
            gear=state['battle_slots'][str(i)];base=0x800ccce8+i*0x170+0xa4
            number(base+0x70,gear.get('gear_armour',0)+gear.get('gear_armour_bonus',0),'H');number(base+0x72,gear.get('gear_ether_defence',0)+gear.get('gear_ether_defence_bonus',0),'H')
            number(base+0x9c,gear.get('gear_frame_attribute9c',0)+gear.get('gear_accuracy_bonus',0),'B');number(base+0x9f,gear.get('gear_frame_attribute9f',0)+gear.get('gear_power_bonus',0),'B')
            number(base+0x9e,gear.get('gear_frame_attribute9e',0)+gear.get('gear_attribute54',0),'B');number(base+0x3f,gear.setdefault('gear_attribute74',gear.get('gear_power_scale',0))+gear.get('gear_attribute56',0),'B')
        number(0x800ccce8+i*0x170+0x15c,state['battle_slots'][str(i)].get('stop_ticks',0),'B')
        for timer in range(13):number(0x800ccce8+i*0x170+0x15d+timer,state['battle_slots'][str(i)].get('status_timers',{}).get(str(timer),0),'B')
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
    from unicorn.mips_const import UC_MIPS_REG_A0
    def call(address,argument=0):
        cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_A0,argument)
        cpu.emu_start(address,0x801ff000,count=20000)
        assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    level=state['battle_slots'][str(attacker)].get('attack_level',0)
    number(0x800c3d3c,0x800ccce8+attacker*0x170+0x148);number(0x800ccce8+attacker*0x170+0x148,level,'B')
    number(0x800ccce8+attacker*0x170+0x149,state['battle_slots'][str(attacker)].get('max_attack_level',0),'B')
    number(0x800d2c34,state['battle'].get('gear_turn_level',level),'B');number(0x800ccce8+0x5fc2,record_index,'B')
    call(handler)
    if gear_driver:
        flags=struct.unpack_from('<H',record,10)[0]
        if read(0x800d2c88+target,1)[0]==0 and flags&0x4800:call(0x8009dbfc,1 if flags&0x800 else 0)
        if post:
            call(0x8009c4b4);call(0x8009cb68,target)
    elif post:
        call(0x800946f4)
        # On-foot driver 80094510..80094560 after the post step: flag 800h runs 80095b44 while the recipient's
        # result is 0 (4000h and 4 select 80095a78 / 800958d8, which physical records never carry).
        flags=struct.unpack_from('<H',record,10)[0]
        if read(0x800d2c88+target,1)[0]==0 and flags&0x800:call(0x80095b44)
    result=copy.deepcopy(state);result['random_seed']=seed
    kinds=struct.unpack('<11b',read(0x800d2c88,11));amounts=struct.unpack('<11I',read(0x800d2c54,44))
    result['battle']['damage']={str(i):dict(type=kinds[i],amount=amounts[i]) for i in range(11)}
    for slot in range(11):
        for offset,key in ((0x4e,'max_hp'),(0x80,'status80'),(0x7c,'status7c'),(0x7a,'commands_enabled'),(0x3a,'kill_tracker'),(0x84,'status84'),(0x88,'status88'),(0x8c,'status8c')):
            result['battle_slots'][str(slot)][key]=struct.unpack('<H',read(0x800ccce8+slot*0x170+offset,2))[0]
        result['battle_slots'][str(slot)]['gear_status7c']=struct.unpack('<H',read(0x800ccce8+slot*0x170+0xa4+0x7c,2))[0]
        result['battle_slots'][str(slot)]['gear_status80']=struct.unpack('<H',read(0x800ccce8+slot*0x170+0xa4+0x80,2))[0]
        result['battle_slots'][str(slot)]['gear_defence_loss']=read(0x800ccce8+slot*0x170+0xa4+0x99,1)[0]
        for offset in (0x82,0x84,0x86):result['battle_slots'][str(slot)][f'gear_status{offset:x}']=struct.unpack('<H',read(0x800ccce8+slot*0x170+0xa4+offset,2))[0]
        result['battle_slots'][str(slot)]['stop_ticks']=read(0x800ccce8+slot*0x170+0x15c,1)[0]
        result['battle_slots'][str(slot)]['status_timers']={str(timer):read(0x800ccce8+slot*0x170+0x15d+timer,1)[0] for timer in range(13)}
        result['battle_slots'][str(slot)]['gear_max_hp']=struct.unpack('<I',read(0x800ccce8+slot*0x170+0xa4+0x64,4))[0]
    result['battle_slots'][str(attacker)]['attack_level']=read(0x800ccce8+attacker*0x170+0x148,1)[0]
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
            calamity=BattleAssetImporter(disc,70,15).battle_state([0,3],mounted_party=(0,3))['battle_slots']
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
                # Flags a800h (Id, Gebler guards): the physical handler ignores 2000h.
                record=bytes.fromhex('0000000000000000000000a800000000001400000000000000000000000000000200000000000000')
                for status in (0,0x2000):
                    state=battle_world();state['random_seed']=seed;state['battle_slots']['0'].update(mounted=False,status7c=status)
                    add(f'uncounterable_physical_{mounted}_{seed}_{status}',record,state,retail_physical(overlay,record,state,3,0,post=True),post=True)
                for divisor in (1,2,3,255):
                    record=bytearray(40);record[0x16]=4;record[0x11]=divisor;record=bytes(record)
                    decoded=BattleRulesCompiler.attack_record(record);state=battle_world();state['random_seed']=seed
                    state['battle_slots']['3']['special_accuracy']=60;state['battle_slots']['0'].update(mounted=mounted,hp=399,gear_hp=75001)
                    catalog=[dict(id='battle.rules.physical.3.0.1',parameters=dict(decoded,operation='ResourceDamage',party=False,hit_modifier=0))]
                    expected=retail_physical(overlay,record,state,3,0,handler=0x80096018)
                    native_application=retail_apply(overlay,expected);reference_application=apply_reference(expected)
                    assert native_application['battle_slots']['0']['gear_hp']==reference_application['battle_slots']['0']['gear_hp']
                    add(f'cave_resource_damage_{mounted}_{seed}_{divisor}',record,state,expected,catalog=catalog)
        # Result kind 4 (80096018), every selector of its jump table 800703a0, both accuracy sources,
        # mounted attacker and target, and the boundary values each selector reads. The 131:1 Big Joe
        # record (selector 4, accuracy 100 from the record) is the first one.
        big_joe=bytes.fromhex('00000000000000000000000000000000000000000000040001000400640000001200000000000000')
        resource_cases=0
        for selector in range(8):
            for mode,chance in ((1,100),(1,0),(1,50),(0,None)):
                for mounted_a,mounted_t in ((False,False),(False,True),(True,False),(True,True)):
                    for seed in (0,1,7):
                        for hp,max_hp,gear_hp,gear_max,ep in ((399,400,75001,99999,20),(0,9999,0,10000,0),(500,300,90000,80000,65535),(65535,65535,99999,99999,6554)):
                            record=bytearray(big_joe);record[0x1a]=selector;record[0x18]=mode;record[0x1c]=chance or 0;record[0x11]=3
                            record=bytes(record);decoded=BattleRulesCompiler.attack_record(record)
                            assert decoded['operation']=='resource_damage' and decoded['stat_selector']==selector
                            state=battle_world();state['random_seed']=seed;state['battle_slots']['3']['special_accuracy']=60
                            for slot,mounted in (('3',mounted_a),('0',mounted_t)):
                                state['battle_slots'][slot].update(mounted=mounted,hp=hp,max_hp=max_hp,gear_hp=gear_hp,gear_max_hp=gear_max,ep=ep,status7c=0x40,status80=0x1000)
                            catalog=[dict(id='battle.rules.physical.3.0.1',parameters=dict(decoded,operation='ResourceDamage',party=False,hit_modifier=0))]
                            expected=retail_physical(overlay,record,state,3,0,handler=0x80096018)
                            add(f'resource_{selector}_{mode}_{chance}_{int(mounted_a)}{int(mounted_t)}_{seed}_{hp}_{gear_hp}',record,state,expected,catalog=catalog)
                            resource_cases+=1
        record=big_joe;decoded=BattleRulesCompiler.attack_record(record);assert decoded==dict(operation='resource_damage',power=0,stat_selector=4,accuracy=100,accuracy_mode=1)
        for seed in (0,1,7,31):
            state=battle_world();state['random_seed']=seed
            catalog=[dict(id='battle.rules.physical.3.0.1',parameters=dict(decoded,operation='ResourceDamage',party=False,hit_modifier=0))]
            expected=retail_physical(overlay,record,state,3,0,handler=0x80096018)
            assert expected['battle']['damage']['0']==dict(type=0,amount=1)
            add(f'big_joe_131_1_{seed}',record,state,expected,catalog=catalog);resource_cases+=1
        print(f'XENO_RESOURCE_DAMAGE_ORACLE handler=80096018 table=800703a0 selectors=8 cases={resource_cases}')
        for mounted in (False,True):
            for power in (0,1,4,255):
                for maximum in (1800,99999,0xffffffff):
                    record=bytearray(40);record[0x16]=7;record[0x11]=power;record=bytes(record)
                    decoded=BattleRulesCompiler.attack_record(record);state=battle_world();state['battle_slots']['0'].update(mounted=mounted,gear_hp=100,gear_max_hp=maximum)
                    catalog=[dict(id='battle.rules.physical.3.0.1',parameters=dict(decoded,operation='GearRepair',party=False,hit_modifier=0))]
                    add(f'cave_gear_repair_{mounted}_{power}_{maximum}',record,state,retail_physical(overlay,record,state,3,0,handler=0x8009bd94),catalog=catalog)
        # A party Gear whose +3f (the last recalculation's engine byte 14) differs from its +74: only +74 + +56 counts.
        for attribute74,attribute56 in ((8,0),(8,2),(12,0),(10,3)):
            record=gear_records[:40];state=battle_world()
            state['battle_slots']['0'].update(mounted=True,gear_engine_output=6,gear_power_scale=10,gear_attribute74=attribute74,gear_attribute56=attribute56)
            add(f'gear_power_attribute_{attribute74}_{attribute56}',record,state,retail_physical(overlay,record,state,0,3),actor=0,target=3,index=0)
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
        # Gear driver coverage with the Calamity encounter's own combatants: the hit
        # thresholds, graze/guard results, part bonuses folded at entry, Ether
        # amplification, weapon rider and post routine all use retail 8009cbc4.
        fei_gear=unpack(banks[16]);bart_gear=unpack(banks[20])
        def gear_case(name,record,state,actor,target,index,post):
            expected=retail_physical(overlay,record,state,actor,target,post=post)
            flags=struct.unpack_from('<H',record,10)[0]
            parameters=dict(power=record[0x11],hit_modifier=struct.unpack_from('<b',record,0x15)[0],party=actor<3,attack_flags=flags,power_components=record[0x10],power_mode=record[0x1a],defence_mode=record[0x1b],element=record[0x22],resist_mask=struct.unpack_from('<H',record,8)[0])
            if record[0x16]:
                decoded=BattleRulesCompiler.attack_record(record,mounted=True)
                parameters=dict(decoded,operation={'gear_status':'GearStatus','gear_repair':'GearRepair','gear_fuel':'GearFuel'}[decoded['operation']],hit_modifier=0,party=actor<3)
            catalog=[dict(id=f'battle.rules.physical.{actor}.{target}.{index}',parameters=parameters)]
            if post:catalog.append(dict(id=f'battle.rules.post.{actor}.{target}.{index}',parameters=dict(party=actor<3,distinct=True)))
            add(name,record,state,expected,actor=actor,target=target,index=index,catalog=catalog,post=False)
            cases[-1]['expected'] += [dict(path=['battle_slots',str(slot),field],value=expected['battle_slots'][str(slot)][field]) for slot in (actor,target) for field in ('status84','gear_status7c','gear_status80','gear_defence_loss')]
            cases[-1]['expected'] += [dict(path=['battle_slots',str(target),'status_timers',str(timer)],value=expected['battle_slots'][str(target)]['status_timers'][str(timer)]) for timer in range(13)]
            cases[-1]['expected'].append(dict(path=['battle_slots',str(target),'fuel'],value=apply_reference(expected)['battle_slots'][str(target)]['fuel']))
        gear_variants=(('plain',{}),('blind',{'a.gear_status7c':0x10}),('exposed',{'t.gear_status7c':0x10}),('stalled',{'t.gear_status7c':0x400}),('guard',{'t.entity_flags':1}),
            ('a_up',{'a.gear_status80':0x80a}),('a_down',{'a.gear_status82':5}),('t_up',{'t.gear_status80':0x405}),('t_down',{'t.gear_status82':0xa}),('ether_mods',{'a.gear_status80':0x40,'t.gear_status80':0x20,'a.gear_status7c':0x100}),
            ('evasive',{'t.status84':0x20}),('half_evasive',{'t.status86':0x40}),('pending',{'t.status80':0x40,'a.status80':0x80}),('reflect',{'t.status32':0xa0}),('sleep',{'t.status80':0x2000,'t.gear_status7c':0x1000}),
            ('parts',{'a.gear_armour_bonus':7,'a.gear_power_bonus':10,'a.gear_accuracy_bonus':5,'a.gear_attribute54':3,'a.gear_attribute56':2,'a.gear_ether_defence_bonus':9,'t.gear_armour_bonus':7,'t.gear_power_bonus':10,'t.gear_accuracy_bonus':5,'t.gear_attribute54':3,'t.gear_attribute56':2,'t.gear_ether_defence_bonus':9}),
            ('aim',{'a.gear_frame_attribute9f':0xf4,'t.gear_frame_attribute9f':0xe1}),('boost',{'a.gear_status80':0x1000}),('rider',{'a.gear_weapon_accuracy0':100,'a.gear_weapon_status_mask0':0x10}),('immune_rider',{'a.gear_weapon_accuracy0':100,'a.gear_weapon_status_mask0':0x10,'t.gear_status7e':0x10}),('ether_shield',{'t.status34':8}))
        def gear_state(seed,changes,actor,target,hit,evade,target_mounted=True):
            state=battle_world();state['random_seed']=seed
            for slot in (0,1,3):state['battle_slots'][str(slot)].update(calamity[str(slot)])
            state['battle_slots'][str(target)]['mounted']=target_mounted
            for slot in (0,1,3):state['battle_slots'][str(slot)]['entity_flags']&=0x7f
            state['battle_slots'][str(actor)]['hit']=hit;state['battle_slots'][str(target)]['evade']=evade
            for path,value in changes.items():
                who,field=path.split('.');state['battle_slots'][str(actor if who=='a' else target)][field]=value
            return state
        for actor,bank,indexes in ((0,fei_gear,(0,1,2,3,4,5,8,11,12,13,14,21)),(1,bart_gear,(0,1,2,3,7,12))):
            for index in indexes:
                record=bank[index*40:(index+1)*40]
                for label,changes in gear_variants:
                    for seed,hit,evade in ((0,11,17),(3,11,60),(5,40,0),(9,0,30),(12,25,25),(14,70,20)):
                        gear_case(f'gear_driver_{actor}_{index}_{label}_{seed}',record,gear_state(seed,changes,actor,3,hit,evade),actor,3,index,post=seed%2==1)
        for index in (17,51,52):
            record=records[index*40:(index+1)*40]
            for target in (0,1):
                for label,changes in gear_variants:
                    for seed,hit,evade in ((1,18,17),(2,18,22),(6,18,60),(11,60,0),(13,0,0)):
                        gear_case(f'gear_driver_enemy_{index}_{target}_{label}_{seed}',record,gear_state(seed,changes,3,target,hit,evade),3,target,index,post=seed%2==1)
        for index in (15,16,17):
            record=fei_gear[index*40:(index+1)*40]
            for label,changes in (('plain',{}),('quick',{'t.status84':0x800}),('guard',{'t.entity_flags':1}),('blind',{'a.gear_status7c':0x10})):
                for seed,hit,evade in ((0,11,17),(4,11,60),(8,90,0)):
                    gear_case(f'gear_driver_foot_{index}_{label}_{seed}',record,gear_state(seed,changes,0,3,hit,evade,target_mounted=False),0,3,index,post=True)
        # Boundary rolls: seeds chosen so the first (and second) source roll lands on each side of
        # the 85/25/115 hit thresholds, the 95 guard threshold and the graze division.
        def seed_with(first,second=None):
            for seed in range(1<<22):
                state=(seed*1103515245+12345)&0xffffffff
                if ((state>>16)&32767)%100!=first:continue
                if second is None or (((state*1103515245+12345)&0xffffffff)>>16&32767)%100==second:return seed
            raise ValueError('No seed produces the requested source rolls.')
        level={'a.gear_frame_attribute9f':0,'a.gear_power_bonus':0,'t.gear_frame_attribute9f':0,'t.gear_power_bonus':0}
        record=fei_gear[40:80];assert struct.unpack_from('<b',record,0x15)[0]==0
        for label,changes,evade,rolls in (('plain',{},30,range(80,90)),('blind',{'a.gear_status7c':0x10},30,range(20,30)),('exposed',{'t.gear_status7c':0x10},50,range(90,100)),('both',{'a.gear_status7c':0x10,'t.gear_status7c':0x10},30,range(50,60))):
            for roll in rolls:
                gear_case(f'gear_driver_edge_first_{label}_{roll}',record,gear_state(seed_with(roll),dict(level,**changes),0,3,30,evade),0,3,1,post=False)
                gear_case(f'gear_driver_edge_second_{label}_{roll}',record,gear_state(seed_with(0,roll),dict(level,**changes),0,3,30,evade),0,3,1,post=False)
        for guard in (0,3,9,10,200):
            gear_case(f'gear_driver_edge_enemy_graze_{guard}',fei_gear[40:80],gear_state(seed_with(0,90),dict(level,**{'t.gear_frame_attribute9c':guard}),0,3,30,30),0,3,1,post=False)
            gear_case(f'gear_driver_edge_party_graze_{guard}',records[52*40:53*40],gear_state(seed_with(0,90),dict(level,**{'t.gear_frame_attribute9c':guard,'t.gear_accuracy_bonus':2}),3,0,30,30),3,0,52,post=False)
        for roll in (93,94,95,96):
            for bonus in (0,5,9,60):
                for target,attack in ((0,records[52*40:53*40]),(1,records[51*40:52*40])):
                    gear_case(f'gear_driver_edge_guard_{roll}_{bonus}_{target}',attack,gear_state(seed_with(roll),{'t.entity_flags':1,'t.gear_accuracy_bonus':bonus},3,target,18,17),3,target,52 if target==0 else 51,post=False)
        for bonus in (0,5,9,60):
            gear_case(f'gear_driver_edge_graze_{bonus}',records[52*40:53*40],gear_state(seed_with(0,90),dict(level,**{'t.gear_accuracy_bonus':bonus}),3,0,30,30),3,0,52,post=False)
        # Other Gear-table kinds used by the cave's mounted enemies: repair (4), fuel loss/restore (6/7),
        # the timed hit-rate condition and the armour-loss status (1), then damage through that loss.
        drain=bytearray(records[65*40:66*40]);drain[0x16]=6;drain=bytes(drain)
        for index,record in ((54,records[54*40:55*40]),(65,records[65*40:66*40]),(66,drain)):
            for target in (0,1,3):
                for capacity,fuel,hp in ((1200,700,900),(65535,10,1),(50,50,2400)):
                    state=gear_state(3,{'t.gear_max_fuel':capacity,'t.max_fuel':capacity,'t.gear_fuel':fuel,'t.fuel':fuel,'t.gear_hp':hp},3,target,18,17)
                    gear_case(f'gear_driver_kind_{index}_{target}_{capacity}',record,state,3,target,index,post=True)
                state=gear_state(3,{'t.gear_status7e':0x80,'t.gear_fuel':500,'t.fuel':500},3,target,18,17)
                gear_case(f'gear_driver_kind_{index}_{target}_protected',record,state,3,target,index,post=True)
        for index in (70,72):
            record=records[index*40:(index+1)*40]
            for target in (0,1):
                for seed in (0,2,5,9):
                    for label,changes in (('plain',{}),('held',{'t.gear_defence_loss':50}),('high',{'t.gear_defence_loss':95}),('immune',{'t.gear_status7e':0x50}),('foot',None)):
                        state=gear_state(seed,changes or {},3,target,18,17,target_mounted=changes is not None)
                        gear_case(f'gear_driver_status_{index}_{target}_{label}_{seed}',record,state,3,target,index,post=seed%2==1)
        # Group 0 conditions of 8009dbfc: record 69 (Rankar Dragon, mask 20h) and the same record with each
        # other timed mask; 20h against a boosting Gear only cancels the Booster.
        for mask in (0x20,0x80,0x100,0x200,0x10):
            record=bytearray(records[69*40:70*40]);struct.pack_into('<H',record,0x1e,mask);record=bytes(record)
            for target in (0,1):
                for seed in (0,2,5):
                    for label,changes in (('plain',{}),('boosting',{'t.gear_status80':0x8000,'t.status84':0x8000}),('immune',{'t.gear_status7e':mask}),('held',{'t.gear_status7c':mask}),('foot',None)):
                        state=gear_state(seed,changes or {},3,target,18,17,target_mounted=changes is not None)
                        gear_case(f'gear_driver_condition_{mask:x}_{target}_{label}_{seed}',record,state,3,target,69,post=seed%2==1)
                        cases[-1]['expected'].append(dict(path=['battle_slots',str(target),'status7c'],value=retail_physical(overlay,record,state,3,target,post=seed%2==1)['battle_slots'][str(target)]['status7c']))
        # Every group/mask pair of the common enemy Gear status records (8009dbfc; groups 0ch/0dh are refused by the
        # decoder), parameters taken from the record bytes as the C# decoder names them: power +11h, accuracy +1ch,
        # group +1dh, mask +1eh.
        def selector_case(name,record,state,target):
            expected=retail_physical(overlay,record,state,3,target)
            parameters=dict(operation='GearStatus',power=record[0x11],accuracy=record[0x1c],group=record[0x1d],mask=struct.unpack_from('<H',record,0x1e)[0],hit_modifier=0,party=False)
            add(name,record,state,expected,actor=3,target=target,index=86,catalog=[dict(id=f'battle.rules.physical.3.{target}.86',parameters=parameters)],post=False)
            cases[-1]['expected'] += [dict(path=['battle_slots',str(slot),field],value=expected['battle_slots'][str(slot)][field]) for slot in (3,target) for field in ('status84','gear_status7c','gear_status80','gear_status82','gear_status84','gear_status86','gear_defence_loss','stop_ticks')]
            cases[-1]['expected'] += [dict(path=['battle_slots',str(target),'status_timers',str(timer)],value=expected['battle_slots'][str(target)]['status_timers'][str(timer)]) for timer in range(13)]
        selector_variants=(('plain',{}),('boosting',{'t.gear_status80':0x8000,'t.status84':0x8000}),('raised',{'t.gear_status80':0xa}),('lowered',{'t.gear_status80':5}),
            ('held84',{'t.gear_status84':0x3300,'t.gear_status80':0x1060,'t.gear_status82':7,'t.gear_status86':0}),('resist86',{'t.gear_status86':0xff00}),('linked',{'t.gear_status7c':0x1401,'t.status7c':0x80}),
            ('immune',{'t.gear_status7e':0xffff}),('foot',None))
        for index in (66,68,71,77,78,79,80,81,84,86,87):
            record=records[index*40:(index+1)*40]
            for target in (0,1):
                for seed in (0,3,9):
                    for label,changes in selector_variants:
                        selector_case(f'gear_selector_{index}_{target}_{label}_{seed}',record,gear_state(seed,changes or {},3,target,18,17,target_mounted=changes is not None),target)
            for accuracy in (0,50):
                low=bytearray(record);low[0x1c]=accuracy;low=bytes(low)
                for seed in (1,4,6):selector_case(f'gear_selector_{index}_accuracy{accuracy}_{seed}',low,gear_state(seed,{},3,0,18,17),0)
        for loss in (1,20,99):
            for seed in (0,7):
                gear_case(f'gear_driver_loss_fei_{loss}_{seed}',fei_gear[2*40:3*40],gear_state(seed,{'t.gear_defence_loss':loss},0,3,90,0),0,3,2,post=False)
                gear_case(f'gear_driver_loss_ether_{loss}_{seed}',fei_gear[21*40:22*40],gear_state(seed,{'t.gear_defence_loss':loss,'t.gear_ether_defence':45},0,3,90,0),0,3,21,post=False)
                for target in (0,1):
                    gear_case(f'gear_driver_loss_enemy_{loss}_{seed}_{target}',records[52*40:53*40],gear_state(seed,{'t.gear_defence_loss':loss},3,target,90,0),3,target,52,post=False)
                    gear_case(f'gear_driver_loss_beam_{loss}_{seed}_{target}',records[17*40:18*40],gear_state(seed,{'t.gear_defence_loss':loss,'t.gear_ether_defence':30,'t.gear_ether_defence_bonus':12},3,target,90,0),3,target,17,post=False)
        for bit in (0,3,15):
            for resistance in (0,5,19,20,200):
                record=bytearray(fei_gear[2*40:3*40]);struct.pack_into('<H',record,8,0x8000>>bit);record=bytes(record)
                state=gear_state(7,{f't.gear_status_duration_{bit}':resistance},0,3,90,0)
                gear_case(f'gear_driver_resist_{bit}_{resistance}',record,state,0,3,2,post=False)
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
        # Billy's gun records (character 4): flags 8820h / 8c20h. 20h leaves the gun power alone (800972f4), 800h
        # rolls the gun's status selector after the post step (80095b44), 8000h is a sure hit.
        billy_records=unpack(banks[8])
        for index in (0,1,2,3,6,7,10,13):
            record=billy_records[index*40:(index+1)*40]
            for seed in (0,7,31):
                for label,(accuracy,group,mask) in (('plain',(0,0,0)),('sure_status',(100,5,0x8000)),('half_status',(50,5,0x8000)),('other_group',(100,7,0x4000)),('barrier',(100,5,0x100))):
                    state=battle_world();state['random_seed']=seed
                    state['battle_slots']['0'].update(power_trait0=40,weapon_trait2=accuracy,weapon_trait3=group,weapon_trait0=mask)
                    expected=retail_physical(overlay,record,state,0,3,post=True)
                    add(f'billy_{index}_{seed}_{label}',record,state,expected,actor=0,target=3,index=index,post=True)
                    cases[-1]['expected'] += [dict(path=['battle_slots','3',field],value=expected['battle_slots']['3'][field]) for field in ('status84','status88','status8c')]
                    cases[-1]['expected'] += [dict(path=['battle_slots','3','status_timers',str(timer)],value=expected['battle_slots']['3']['status_timers'][str(timer)]) for timer in range(13)]
            # A guarding target (entity +15a bit 1, the graze roll at 80094ee4) against the sure-hit flag 8000h.
            for seed in (0,7):
                state=battle_world();state['random_seed']=seed;state['battle_slots']['3']['entity_flags']=1
                expected=retail_physical(overlay,record,state,0,3)
                assert expected['battle']['damage']['3']['type']==0,(index,seed,expected['battle']['damage']['3'])
                add(f'billy_{index}_{seed}_guard',record,state,expected,actor=0,target=3,index=index)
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
