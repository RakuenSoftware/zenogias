"""Native damage/drain contracts; --owned-disc also checks the retail MIPS handler.

Unicorn is used only as a bounded offline reference in the owned-disc check;
no emulation or original instructions are installed into the game runtime.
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

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from asset_pipeline.rig_assets import RigAssetImporter


def world():
    value=copy.deepcopy(BattleRulesCompiler.damage_application()['initial_world'])
    value['battle_slots']={str(i):dict(filled=True,mounted=False,hidden=False,hp=40,max_hp=100,ep=20,max_ep=60,gear_hp=400,gear_max_hp=1000,gear_status7c=0,status7c=0,status88=0,status8a=0,status32=0,status34=0,status36=0,status38=0,status80=0,status84=0,status86=0,status8c=0,status8e=0,command_loadout=0,commands_enabled=0,commands_default=0,kill_tracker=0,fuel=40,max_fuel=90,row=0,member=i-3 if i>2 else i,special_accuracy=100) for i in range(11)}
    value['battle_formations']={str(i):dict(count=8,member_mask=255) for i in range(32)}
    value['random_seed']=0
    return value


def apply_reference(state):
    result=copy.deepcopy(state);battle=result['battle'];battle['damage_result_mask']=0
    signed16=lambda value:(value+32768)%65536-32768
    for slot in range(11):
        actor=result['battle_slots'][str(slot)];damage=battle['damage'][str(slot)];kind,amount=damage['type'],damage['amount'];mounted=actor['mounted'];changed=False
        if not actor['filled']:continue
        if actor['status7c']&32768:battle['damage_result_mask']|=1<<slot;continue
        if kind in (0,5,7,8):
            stat='gear_hp' if mounted else 'hp'
            actor[stat]=max(0,(actor[stat] if mounted else signed16(actor[stat]))-((amount&65535) if mounted else signed16(amount)))& (0xffffffff if mounted else 65535);changed=True
            if actor[stat]==0:
                battle['damage_result_mask']|=1<<slot;actor['status7c']|=32768
                if mounted:actor['gear_status7c']|=32768
                if slot>2:
                    formation=result['battle_formations'][str(actor['row']+8+(16 if mounted else 0))]
                    formation['count']=(formation['count']-1)&255;formation['member_mask']&=255^(1<<actor['member'])
        elif kind in (1,9):actor['ep']=max(0,signed16(actor['ep'])-signed16(amount))&65535
        elif kind==2:
            if not mounted or battle['heal_base_stats']:actor['hp']=min((actor['hp']+amount)&65535,actor['max_hp'])
            else:actor['gear_hp']=min((actor['gear_hp']+amount)&0xffffffff,actor['gear_max_hp'])
            changed=True
        elif kind==3:
            if not mounted or battle['heal_base_stats']:actor['ep']=min((actor['ep']+amount)&65535,actor['max_ep'])
        elif kind==10:actor['fuel']=max(0,actor['fuel']-amount)&65535;changed=True
        elif kind==11:actor['fuel']=min((actor['fuel']+amount)&65535,actor['max_fuel']);changed=True
        if changed:battle['hp_changed'][str(slot)]=1
    return result


def retail_result(overlay,attack,state,attacker,target,status=None):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_PC
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN)
    cpu.mem_map(0,0x200000)
    def write(address,data):cpu.mem_write(address&0x1fffffff,data)
    def read(address,size):return cpu.mem_read(address&0x1fffffff,size)
    write(0x8006faf0,overlay)
    def word(address,value):write(address,struct.pack('<I',value&0xffffffff))
    word(0x800c3dfc,0x80100000);write(0x80100000,attack)
    for key,address in ((attacker,0x80100200),(target,0x80100400)):
        actor=state['battle_slots'][str(key)]
        for offset,field in ((0x4c,'hp'),(0x4e,'max_hp'),(0x52,'max_ep'),(0x7c,'status7c'),(0x7e,'status7e'),(0x88,'status88'),(0x8a,'status8a')):write(address+offset,struct.pack('<H',actor.get(field,0)&65535))
        write(address+0x60,bytes([actor['special_accuracy']]))
    word(0x800c3e00,0x80100200);word(0x800c3e34,0x80100400);word(0x800c34b0,0x80110000)
    write(0x800c3e04,bytes([attacker]));write(0x800c3e50,bytes([target]))
    write(0x80115fa0,b'\xff'*11);write(0x80115f6c,bytes(44))
    seed=state['random_seed'];draws=0
    def random(machine,address,size,context):
        nonlocal seed,draws
        seed=(seed*1103515245+12345)&0xffffffff;draws+=1
        machine.reg_write(UC_MIPS_REG_V0,(seed>>16)&32767)
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,random,begin=0x8003fa38,end=0x8003fa38)
    cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    write(0x80110000+target*0x170+0x15a,bytes([128 if state['battle_slots'][str(target)]['mounted'] else 0]))
    cpu.emu_start(0x80095a78 if status is not None else 0x80095d4c,0x801ff000,count=10000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and draws==(0 if status is not None and state['battle_slots'][str(target)]['mounted'] else 1)
    if status is not None:status.append(struct.unpack('<H',read(0x80100400+0x7c,2))[0])
    types=struct.unpack('<11b',read(0x80115fa0,11));amounts=struct.unpack('<11I',read(0x80115f6c,44))
    return seed,{str(i):dict(type=types[i],amount=amounts[i]) for i in range(11)}


CLEARED=((0x7a,'commands_enabled'),(0x7c,'status7c'),(0x80,'status80'),(0x84,'status84'),(0x88,'status88'),(0x8c,'status8c'))


def retail_clear(overlay,attack,state,target):
    """Run result kind 5 (80095bac) on the target entity record; only the kernel rand() is supplied."""
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_PC
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    assert struct.unpack_from('<I',overlay,0x800c348c+5*4-0x8006faf0)[0]==0x80095bac
    cpu.mem_write(0x6faf0,overlay);cpu.mem_write(0xc3dfc,struct.pack('<I',0x80100000));cpu.mem_write(0x100000,attack)
    cpu.mem_write(0xc3e34,struct.pack('<I',0x80100400));cpu.mem_write(0xc34b0,struct.pack('<I',0x80110000));cpu.mem_write(0xc3e50,bytes([target]))
    actor=state['battle_slots'][str(target)];record=bytearray(b'\xa5'*0x170)
    for offset,field in CLEARED:struct.pack_into('<H',record,offset,actor[field])
    cpu.mem_write(0x100400,bytes(record));cpu.mem_write(0x115fa0,b'\xff'*11);cpu.mem_write(0x115f6c,bytes(44))
    seed=state['random_seed'];draws=0
    def random(machine,address,size,context):
        nonlocal seed,draws
        seed=(seed*1103515245+12345)&0xffffffff;draws+=1
        machine.reg_write(UC_MIPS_REG_V0,(seed>>16)&32767);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,random,begin=0x8003fa38,end=0x8003fa38)
    cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    cpu.emu_start(0x80095bac,0x801ff000,count=10000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and draws==1
    after=bytes(cpu.mem_read(0x100400,0x170));owned={offset+index for offset,_ in CLEARED for index in (0,1)}
    assert all(after[index]==0xa5 for index in range(0x170) if index not in owned)
    types=struct.unpack('<11b',cpu.mem_read(0x115fa0,11));assert bytes(cpu.mem_read(0x115f6c,44))==bytes(44)
    return seed,{field:struct.unpack_from('<H',after,offset)[0] for offset,field in CLEARED},{str(i):dict(type=types[i],amount=0) for i in range(11)}


def retail_apply(overlay,state):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
    from unicorn.mips_const import UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_A0,UC_MIPS_REG_PC
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    def write(address,data):cpu.mem_write(address&0x1fffffff,data)
    def number(address,value,fmt='H'):write(address,struct.pack('<'+fmt,value & (0xffffffff if fmt=='I' else 65535 if fmt=='H' else 255)))
    def read(address,fmt='H'):return struct.unpack('<'+fmt,cpu.mem_read(address&0x1fffffff,struct.calcsize(fmt)))[0]
    write(0x8006faf0,overlay);number(0x800c3eac,0x80110000,'I')
    number(0x800c48e8,0);number(0x800c2050,int(state['battle']['heal_base_stats']),'B')
    fields=((0x4c,'hp','H'),(0x4e,'max_hp','H'),(0x50,'ep','H'),(0x52,'max_ep','H'),(0x7c,'status7c','H'),(0xdc,'fuel','H'),(0xde,'max_fuel','H'),(0x104,'gear_hp','I'),(0x108,'gear_max_hp','I'),(0x120,'gear_status7c','H'))
    for i in range(11):
        actor=state['battle_slots'][str(i)];base=0x800ccce8+i*0x170
        for offset,key,fmt in fields:number(base+offset,actor[key],fmt)
        number(0x800d2dcc+i,int(actor['filled']),'B')
        for offset,key in ((4,'row'),(5,'member'),(8,'mounted')):number(0x800c3eb0+i*0x1c+offset,int(actor[key]),'B')
        number(0x800d32a1+i*8,int(actor['mounted']),'B')
        number(0x801102eb+i,state['battle']['hp_changed'][str(i)],'B')
        number(0x800c3fe8+i*2,state['battle']['damage'][str(i)]['amount'])
        number(0x800c4000+i,state['battle']['damage'][str(i)]['type'],'B')
    for i in range(32):
        formation=state['battle_formations'][str(i)]
        number(0x800d301c+i*4,formation['count'],'B');number(0x800d301d+i*4,formation['member_mask'],'B')
    cpu.reg_write(UC_MIPS_REG_A0,0);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    cpu.emu_start(0x80085618,0x801ff000,count=20000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    result=copy.deepcopy(state)
    for i in range(11):
        for offset,key,fmt in fields:result['battle_slots'][str(i)][key]=read(0x800ccce8+i*0x170+offset,fmt)
        result['battle']['hp_changed'][str(i)]=read(0x801102eb+i,'B')
    for i in range(32):result['battle_formations'][str(i)]=dict(count=read(0x800d301c+i*4,'B'),member_mask=read(0x800d301d+i*4,'B'))
    result['battle']['damage_result_mask']=read(0x800c48e8)
    return result


def main():
    cases=[];package=BattleRulesCompiler.damage_application()
    def add(name,state,catalog=None,expected=None):
        result=apply_reference(state) if expected is None else expected
        assertions=[]
        for i,actor in result['battle_slots'].items():
            assertions += [dict(path=['battle_slots',i,key],value=actor[key]) for key in ('hp','ep','gear_hp','status7c','gear_status7c','fuel')]
        for i,formation in result['battle_formations'].items():assertions += [dict(path=['battle_formations',i,key],value=formation[key]) for key in ('count','member_mask')]
        assertions += [dict(path=['battle','damage_result_mask'],value=result['battle']['damage_result_mask'])]
        assertions += [dict(path=['battle','hp_changed',i],value=value) for i,value in result['battle']['hp_changed'].items()]
        if expected is not None:
            assertions.append(dict(path=['random_seed'],value=result['random_seed']))
            for i,damage in result['battle']['damage'].items():assertions += [dict(path=['battle','damage',i,key],value=damage[key]) for key in ('type','amount')]
        cases.append(dict(name=name,catalog=catalog or package['catalog'],world=state,configuration=dict(transition_budget=1024),expected=assertions))
    state=world();state['battle']['damage']['3']=dict(type=0,amount=9999)
    add('idle_damage',state,expected=copy.deepcopy(state))
    for slot in (0,3,10):
        for mounted in (False,True):
            for kind in range(-1,12):
                state=world();state['battle_slots'][str(slot)]['mounted']=mounted;state['battle']['damage_request']=1;state['battle']['damage'][str(slot)]=dict(type=kind,amount=500)
                add(f'result_{slot}_{mounted}_{kind}',state)
    for name,kind,amount,field,value in (
        ('hp_nonlethal',0,39,'hp',40),('hp_exact_death',0,40,'hp',40),('hp_zero_damage',0,0,'hp',40),
        ('hp_signed_heal',2,32767,'hp',40),('ep_signed_damage',1,65535,'ep',20),
        ('fuel_wrap',11,1000,'fuel',65000),('gear_hp_heal',2,9999,'gear_hp',400),
    ):
        state=world();state['battle_slots']['3'][field]=value;state['battle_slots']['3']['mounted']=name=='gear_hp_heal';state['battle']['damage_request']=1;state['battle']['damage']['3']=dict(type=kind,amount=amount);add(name,state)
    for absent in ('dead','empty'):
        state=world();state['battle']['damage_request']=1;state['battle']['damage']['3']=dict(type=0,amount=9999)
        state['battle_slots']['3']['status7c']=32768 if absent=='dead' else 0;state['battle_slots']['3']['filled']=absent!='empty';add(absent,state)
    for kind in (2,3):
        state=world();state['battle']['damage_request']=1;state['battle']['heal_base_stats']=True;state['battle_slots']['3']['mounted']=True;state['battle']['damage']['3']=dict(type=kind,amount=500);add(f'base_heal_on_gear_{kind}',state)
    for mode in (0,1,2,3,5):
        record=bytearray(40);record[0x16]=3;record[0x18]=1;record[0x1c]=100;record[0x1a]=mode;record[0x11]=4
        state=world();state['battle'].update(attack_request=1,attack_completed=0,attack_actor=4,attack_target=0,attack_id=9)
        calculated=copy.deepcopy(state);calculated['random_seed']=12345
        amount=39 if mode==5 else 12 if mode in (2,3) else 20
        calculated['battle']['damage']['4']=dict(type=3 if mode in (2,3) else 2,amount=amount)
        calculated['battle']['damage']['0']=dict(type=1 if mode in (2,3) else 0,amount=amount)
        add(f'synthetic_drain_{mode}',state,[BattleRulesCompiler.drain(bytes(record),4,0,9)]+package['catalog'],apply_reference(calculated))
    if '--owned-disc' in sys.argv:
        with XenogearsDisc(next((Path(arg.split('=',1)[1]) for arg in sys.argv if arg.startswith('--disc=')),Path(__file__).resolve().parents[1]/'disc1.bin')) as disc:
            overlay=unpack(disc.file(disc.dirs[1]+14))
            assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
            records=unpack(RigAssetImporter.parts(disc.file(disc.dirs[12]+1))[3])
            installed=BattleRulesCompiler.from_disc(disc,15,5)
        for fixture in [case for case in cases if not case['name'].startswith('synthetic_drain') and case['name']!='idle_damage']:
            retail=retail_apply(overlay,fixture['world'])
            for assertion in fixture['expected']:
                actual=retail
                for key in assertion['path']:actual=actual[key]
                assert actual==assertion['value'],(fixture['name'],assertion['path'],actual,assertion['value'])
        # Compare both original mountain drain records and all defined source
        # stat selectors against the actual bounded retail function.
        for mode in (0,1,2,3,5):
            record=bytearray(records[9*40:10*40]);record[0x1a]=mode
            for seed in (0,1,2,3,17,63):
                for chance in (0,100):
                    state=world();state['random_seed']=seed;state['battle_slots']['4']['special_accuracy']=chance
                    seed_after,damage=retail_result(overlay,bytes(record),state,4,0)
                    calculated=copy.deepcopy(state);calculated['random_seed']=seed_after;calculated['battle']['damage']=damage
                    state['battle'].update(attack_request=1,attack_completed=0,attack_actor=4,attack_target=0,attack_id=9)
                    expected=apply_reference(calculated)
                    add(f'retail_drain_{mode}_{seed}_{chance}',state,[BattleRulesCompiler.drain(bytes(record),4,0,9)]+package['catalog'],expected)
        # The EP drain's immunity path must still consume its accuracy roll.
        record=records[10*40:11*40];state=world();state['battle_slots']['0']['status88']=0x200
        seed_after,damage=retail_result(overlay,record,state,4,0)
        calculated=copy.deepcopy(state);calculated['random_seed']=seed_after;calculated['battle']['damage']=damage
        state['battle'].update(attack_request=1,attack_completed=0,attack_actor=4,attack_target=0,attack_id=10)
        add('retail_ep_immunity',state,[BattleRulesCompiler.drain(record,4,0,10)]+package['catalog'],apply_reference(calculated))
        for mounted in (False,True):
            for immune in (False,True):
                for chance in (0,100):
                    for rng in (0,1,17):
                        record=bytearray(records[34*40:35*40]);record[0x1c]=chance
                        state=world();state['random_seed']=rng;state['battle_slots']['0'].update(mounted=mounted,status7e=0x400 if immune else 0,status7c=2)
                        status=[];seed_after,damage=retail_result(overlay,bytes(record),state,4,0,status)
                        calculated=copy.deepcopy(state);calculated['random_seed']=seed_after;calculated['battle']['damage']=damage;calculated['battle_slots']['0']['status7c']=status[0]
                        add(f'retail_status_{mounted}_{immune}_{chance}_{rng}',state,expected=apply_reference(calculated))
                        cases[-1]['native_attack']=BattleRulesCompiler.attack_record(bytes(record))
        # Result kind 5 (80095bac). Mask c0 with accuracy 100 is the record of battles 152:13/15.
        for mask in (0xc0,0x80,0x40,0x20,0x10,0x08,0xf8,0x07,0xff,0):
            for chance in (100,0,50):
                for rng in (0,1,17):
                    for mounted,statuses in ((False,0xffff),(True,0xffff),(False,0x5a5a)):
                        record=bytearray(40);record[0x16]=5;record[0x1c]=chance;record[0x1d]=mask;record[0x20]=0x12
                        state=world();state['random_seed']=rng;state['battle_slots']['0'].update(mounted=mounted,**{field:statuses for _,field in CLEARED})
                        seed_after,cleared,damage=retail_clear(overlay,bytes(record),state,0)
                        calculated=copy.deepcopy(state);calculated['random_seed']=seed_after;calculated['battle']['damage']=damage;calculated['battle_slots']['0'].update(cleared)
                        add(f'retail_status_clear_{mask}_{chance}_{rng}_{mounted}_{statuses}',state,expected=apply_reference(calculated))
                        cases[-1]['native_attack']=BattleRulesCompiler.attack_record(bytes(record))
                        cases[-1]['expected'] += [dict(path=['battle_slots','0',field],value=value) for field,value in cleared.items()]+[dict(path=['random_seed'],value=seed_after)]
        state=world();state.update(copy.deepcopy(installed['initial_world']));state['battle'].update(attack_request=1,attack_actor=4,attack_target=0,attack_id=9)
        record=records[9*40:10*40];seed_after,damage=retail_result(overlay,record,state,4,0)
        calculated=copy.deepcopy(state);calculated['random_seed']=seed_after;calculated['battle']['damage']=damage
        add('installed_mountain_drain',state,installed['catalog'],apply_reference(calculated))
        assert installed['source']['pending_damage_kinds']==[] and not installed['source']['pending_post_attack_rules'] and installed['source']['pending_reaction_and_end_turn_host']
    with tempfile.TemporaryDirectory(prefix='xeno-battle-rules-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(cases))
        result=subprocess.run(['dotnet','run','--project',str(Path(__file__).resolve().parents[1]/'tests/domain/XenoDomainContracts.csproj'),'--','--damage-application-cases='+str(fixture)],capture_output=True,text=True,timeout=120)
        assert result.returncode==0 and 'XENO_NATIVE_DAMAGE_APPLICATION_PASS' in result.stdout,result.stdout+result.stderr
        print(f'XENO_BATTLE_RULES_PASS cases={len(cases)} retail_handler={int("--owned-disc" in sys.argv)}')


if __name__=='__main__':main()
