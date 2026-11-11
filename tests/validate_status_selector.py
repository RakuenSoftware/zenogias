"""Compare the native on-foot status result (kind 2) with the owned US handler.

Retail 80095a78 calls 80097964(accuracy, group, mask) -- two jump tables at 800703c0 and 800703e8, the
party check 80099498 and the condition notice 8009b684 -- then 800995a0 for the duration. Unicorn runs
that code as a bounded offline reference only; nothing of it is installed into the game runtime.
Usage: validate_status_selector.py [disc1.bin]
"""
import copy
import hashlib
import json
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.battle_rules import BattleRulesCompiler
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from tests.validate_battle_rules import world

ENTITY=0x800ccce8
WORDS=((0x32,'status32'),(0x7a,'commands_enabled'),(0x7c,'status7c'),(0x7e,'status7e'),(0x80,'status80'),(0x82,'status82'),(0x84,'status84'),(0x86,'status86'),(0x88,'status88'),(0x8a,'status8a'),(0x8c,'status8c'),(0x8e,'status8e'))
CHANGED=('commands_enabled','status7c','status80','status84','status88','status8c')
# The four records of battle 131:2 (Scud), as the battle survey reports them.
SCUD=('00000000000000000000000000000000000000000000020000000000640000081200000000000000',
      '00000000000000000000000000000000000000000000020000000000640000021200000000000000',
      '00000000000000000000000000000000000000000000020000000000640000011200000000000000',
      '00000000000000000000000000000000000000000000020000000000640500801200000000000000')


def retail_status(overlay,record,state,attacker,target,party_size):
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_RA,UC_MIPS_REG_SP,UC_MIPS_REG_V0,UC_MIPS_REG_PC
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    def write(address,data):cpu.mem_write(address&0x1fffffff,bytes(data))
    def number(address,value,fmt):write(address,struct.pack('<'+fmt,value))
    def read(address,fmt):return struct.unpack('<'+fmt,cpu.mem_read(address&0x1fffffff,struct.calcsize(fmt)))[0]
    write(0x8006faf0,overlay)
    assert struct.unpack_from('<I',overlay,0x800c348c+2*4-0x8006faf0)[0]==0x80095a78
    number(0x800c3dfc,0x80100000,'I');write(0x80100000,record)
    for slot in range(11):
        actor=state['battle_slots'][str(slot)];base=ENTITY+slot*0x170
        for offset,key in WORDS:number(base+offset,actor.get(key,0),'H')
        number(base+0x15a,0x80 if actor['mounted'] else 0,'B')
        write(base+0x15c,[actor.get('stop_ticks',0)]+[actor.get('status_timers',{}).get(str(i),0) for i in range(13)])
    number(0x800c3e00,ENTITY+attacker*0x170,'I');number(0x800c3e34,ENTITY+target*0x170,'I')
    number(0x800c3e04,attacker,'B');number(0x800c3e50,target,'B');number(0x800c34b0,ENTITY,'I');number(0x800c34ad,party_size,'B')
    write(ENTITY+0x5fa0,b'\xff'*11);write(ENTITY+0x5f6c,bytes(44));number(ENTITY+0x5fc7,0,'B')
    seed=state['random_seed'];draws=0
    def random(machine,address,size,context):
        nonlocal seed,draws
        seed=(seed*1103515245+12345)&0xffffffff;draws+=1
        machine.reg_write(UC_MIPS_REG_V0,(seed>>16)&32767);machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    cpu.hook_add(UC_HOOK_CODE,random,begin=0x8003fa38,end=0x8003fa38)
    cpu.reg_write(UC_MIPS_REG_RA,0x801ff000);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000)
    cpu.emu_start(0x80095a78,0x801ff000,count=20000)
    assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000 and draws==(0 if state['battle_slots'][str(target)]['mounted'] else 1)
    assert bytes(cpu.mem_read((ENTITY+0x5f6c)&0x1fffffff,44))==bytes(44)
    result=dict(seed=seed,message=read(ENTITY+0x5fc7,'B'),types=list(struct.unpack('<11b',cpu.mem_read((ENTITY+0x5fa0)&0x1fffffff,11))),slots={})
    for slot in range(11):
        base=ENTITY+slot*0x170
        result['slots'][slot]=dict({key:read(base+offset,'H') for offset,key in WORDS},stop_ticks=read(base+0x15c,'B'),status_timers=[read(base+0x15d+i,'B') for i in range(13)])
    return result


def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(next((arg for arg in sys.argv[1:] if not arg.startswith('-')),root/'disc1.bin')) as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    for raw,(group,mask) in zip(SCUD,((0,0x800),(0,0x200),(0,0x100),(5,0x8000))):
        assert BattleRulesCompiler.attack_record(bytes.fromhex(raw))==dict(operation='status',power=0,accuracy=100,group=group,mask=mask)
    masks={0:(0x2000,0x1000,0x800,0x400,0x200,0x100,1,2,0x2002,0x1001,0x10),2:(0x2000,0x1000,0x800,0x400,0x20,1,0x100),
           5:(0x8000,0x4000,0x2000,0x1000,0x800,0x1800,1),7:(8,2,1,4,0xa,5,0x8000,0x4000,0x1000,0xf000,0xf00,0x10),
           9:(0x8000,0x4000,0x2000,0x1000,0x800,0x400,0x200,0x100,0xf000,0xff00,0x1),1:(0x8000,),3:(0x800,),4:(1,),6:(0x10,),8:(0x200,),10:(0x8000,),200:(0x400,)}
    states=(('plain',{}),('immune',dict(status7e=0xffff,status82=0xffff,status7c=1,status80=1,status8e=0xff00)),
            ('tiers5',dict(status88=5,status8c=0x3300)),('tiersa',dict(status88=0xa,status8c=0xc0c0,status8e=0xf000)),
            ('active',dict(status7c=0x1000,status84=0x8000,status80=0x40,commands_enabled=0x35,status7e=0x400)),
            ('mounted',dict(mounted=True)),('caster_long',{'caster.status8a':0x2000,'status32':0x40,'status88':4,'status8a':8}))
    cases=[];oracle=0
    def case(name,record,state,party_size=3):
        nonlocal oracle
        retail=retail_status(overlay,record,state,4,0,party_size);oracle+=1
        state['battle'].update(damage_request=0,damage_completed=0)
        expected=[dict(path=['random_seed'],value=retail['seed']),dict(path=['battle','condition_message'],value=retail['message'])]
        expected+=[dict(path=['battle','damage',str(i),'type'],value=value) for i,value in enumerate(retail['types'])]
        for slot in (0,4):
            values=retail['slots'][slot]
            expected+=[dict(path=['battle_slots',str(slot),key],value=values[key]) for key in CHANGED+('stop_ticks',)]
            expected+=[dict(path=['battle_slots',str(slot),'status_timers',str(i)],value=value) for i,value in enumerate(values['status_timers'])]
        cases.append(dict(name=name,catalog=[],world=state,configuration=dict(transition_budget=1024),expected=expected,native_attack=BattleRulesCompiler.attack_record(record)))
        cases[-1]['world']['party_size']=party_size
    def base_state(seed,changes):
        state=world();state['random_seed']=seed
        for slot,actor in state['battle_slots'].items():actor.update(stop_ticks=9,status_timers={str(i):30+i for i in range(13)},commands_enabled=0x21)
        for key,value in changes.items():
            who,field=key.split('.') if '.' in key else ('target',key)
            state['battle_slots']['4' if who=='caster' else '0'][field]=value
        return state
    for group,options in masks.items():
        for mask in options:
            for flags,power in ((0,0),(0,7),(0x4000,200),(0,255)):
                for label,changes in states:
                    for chance,seed in ((100,0),(0,1),(50,7),(50,1)):
                        record=bytearray(40);record[0x16]=2;record[0x11]=power;record[0x1c]=chance;record[0x1d]=group;struct.pack_into('<H',record,0x1e,mask);struct.pack_into('<H',record,10,flags);record[0x20]=0x12
                        case(f'status_{group}_{mask:x}_{flags:x}_{power}_{label}_{chance}_{seed}',bytes(record),base_state(seed,changes))
    # 80099498: the second-tier (+7c bit 2) condition needs the party count and its members' c002 bits.
    for party_size in (2,3):
        # An empty party slot's entity record is taken as cleared (its +7c holds no c002 bit); the native
        # check counts filled slots only.
        for down in (((),(1,),(0,1)) if party_size==2 else ((),(1,),(1,2),(0,1,2))):
            for mask in (2,0x2002):
                record=bytearray(40);record[0x16]=2;record[0x1c]=100;struct.pack_into('<H',record,0x1e,mask);record[0x20]=0x12
                state=base_state(0,{})
                for slot in down:state['battle_slots'][str(slot)]['status7c']|=0x4000
                case(f'party_{party_size}_{len(down)}_{mask:x}',bytes(record),state,party_size)
    for index,raw in enumerate(SCUD):
        for seed in (0,1,7,31):
            for label,changes in states:case(f'scud_131_2_{index}_{seed}_{label}',bytes.fromhex(raw),base_state(seed,changes))
    print(f'XENO_STATUS_SELECTOR_ORACLE handlers=80095a78,80097964,80099498,8009b684,800995a0 tables=800703c0,800703e8 cases={oracle}')
    with tempfile.TemporaryDirectory(prefix='xeno-status-selector-') as temporary:
        fixture=Path(temporary)/'cases.json';fixture.write_text(json.dumps(cases))
        result=subprocess.run(['dotnet','run','--project',str(root/'tests/domain/XenoDomainContracts.csproj'),'--','--damage-application-cases='+str(fixture)],capture_output=True,text=True,timeout=600)
        assert result.returncode==0 and 'XENO_NATIVE_DAMAGE_APPLICATION_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_DAMAGE_APPLICATION_PASS' in line))
    print(f'XENO_STATUS_SELECTOR_PASS cases={len(cases)}')


if __name__=='__main__':main()
