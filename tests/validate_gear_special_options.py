# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the native Special Options rules with the retail Gear modal 8008cfb8 and its confirm 8008cde4.

8008cfb8 (opened by 80083780 on Gear page 18h) runs offline on the owned battle overlay with scripted
per-frame input codes (800d3014: 1 down, 3 up, 4 confirm, 5 cancel) and scripted answers of the target
selector 80085084 (1 chosen, 0 cancelled). Random pilot words (8006ed0e+char*32), command words (entity
+7ah), Gear ids (+a0h), fuel (+dch) and option records (800cef10+slot*690h+(37+i)*28h: descriptor +0, cost
+24h) drive the list (the command table [800c3eac]+slot*40h+1ch, random here, is not read) it hands to 800930ac, the help calls 800939cc makes (80093578 / 8009382c, drawn only
for an available option), the cursor glyphs of 80090b90 (80076a10), error sounds (8008aa74 4fh), the queued
descriptor, the fuel left and state +2e6. The cost rule of 80097d5c (Fix Frame HP) and the result of Gear
kind 3 (8009e278) run as retail code too. Every case is compared with GearSpecialOptions in the domain
contracts. The game never runs these instructions.
"""
import hashlib
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack

ENTITY=0x800ccce8
RECORDS=0x800cef10
WORK2=0x80180000
STATE=0x80190000
HUD=0x801a0000
STOP=0x801ff000


def main():
    from unicorn import Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN,UC_HOOK_CODE
    from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0,UC_MIPS_REG_SP,UC_MIPS_REG_T1,UC_MIPS_REG_T2,UC_MIPS_REG_T3
    root=Path(__file__).resolve().parents[1]
    arguments=[argument for argument in sys.argv[1:] if not argument.startswith('--')]
    dump=next((argument[7:] for argument in sys.argv[1:] if argument.startswith('--dump=')),None)
    disc_path=arguments[0] if arguments else root/'disc1.bin'
    with XenogearsDisc(disc_path) as disc:overlay=unpack(disc.file(disc.dirs[1]+14))
    assert hashlib.sha256(overlay).hexdigest()=='1830b4ef1fe37129972fc310dfad534f8161d6c0b123e74254c3711334a3e291'
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    def u8(address,value):cpu.mem_write(address&0x1fffffff,bytes((value&255,)))
    def u16(address,value):cpu.mem_write(address&0x1fffffff,struct.pack('<H',value&0xffff))
    def u32(address,value):cpu.mem_write(address&0x1fffffff,struct.pack('<I',value&0xffffffff))
    def r8(address):return cpu.mem_read(address&0x1fffffff,1)[0]
    def r16(address):return struct.unpack('<H',cpu.mem_read(address&0x1fffffff,2))[0]
    session={}
    def ret(machine,value=None):
        if value is not None:machine.reg_write(UC_MIPS_REG_V0,value)
        machine.reg_write(UC_MIPS_REG_PC,machine.reg_read(UC_MIPS_REG_RA))
    def hook(address,function):cpu.hook_add(UC_HOOK_CODE,lambda machine,at,size,data:function(machine),begin=address,end=address)
    def frame(machine):
        # 800716d8: one vertical blank; the next scripted input code lands in 800d3014.
        if not session['inputs']:machine.emu_stop();session['exhausted']=True;return
        u8(0x800d3014,session['inputs'].pop(0));session['frames']+=1;ret(machine)
    def listing(machine):
        entries=bytes(cpu.mem_read(machine.reg_read(UC_MIPS_REG_A1)&0x1fffffff,4));costs=struct.unpack('<4H',cpu.mem_read(machine.reg_read(UC_MIPS_REG_A2)&0x1fffffff,8))
        session['list']=[list(entries),list(costs)];ret(machine)
    def help_name(machine):session['events'].append(['help',machine.reg_read(UC_MIPS_REG_A1)&255]);ret(machine)
    def glyph(machine):
        session['events'].append(['cursor',machine.reg_read(UC_MIPS_REG_A0)&0xffff,machine.reg_read(UC_MIPS_REG_A2)&0xffff,machine.reg_read(UC_MIPS_REG_A3)&0xffff]);ret(machine,1)
    def sound(machine):session['events'].append(['sound',machine.reg_read(UC_MIPS_REG_A0)&255]);ret(machine)
    def target(machine):
        session['events'].append(['target',machine.reg_read(UC_MIPS_REG_A0)&0xffff,machine.reg_read(UC_MIPS_REG_A1)&255]);ret(machine,session['answers'].pop(0) if session['answers'] else 0)
    for address in (0x8008f8f4,0x80077698,0x8007765c,0x80077980,0x8008fa60,0x8008cd28,0x8009382c):hook(address,lambda machine:ret(machine))
    hook(0x800716d8,frame);hook(0x800930ac,listing);hook(0x80093578,help_name);hook(0x80076a10,glyph);hook(0x8008aa74,sound);hook(0x80085084,target)
    rng=random.Random(0x5e0)
    cases=[]
    for number in range(600):
        cpu.mem_write(0,bytes(0x200000));cpu.mem_write(0x8006faf0&0x1fffffff,overlay)
        u32(0x800d2d28,WORK2);u32(0x800c3eac,STATE);u32(0x800c3ea4,HUD)
        slot=number%3;character=rng.randrange(11);u8(0x800d2d24+slot,character)
        learned=rng.choice((0,0x8000,0x4000,0xf000,0xa000,0x5000,rng.randrange(0x10000)))
        disabled=rng.choice((0,0,4,2,1,0x1000,0x1007,rng.randrange(0x10000)))
        gear=rng.randrange(20);fuel=rng.choice((0,1,59,60,600,999,1000,1200,3000,rng.randrange(0x10000)))
        u16(0x8006ed0e+character*32,learned);entity=ENTITY+slot*0x170
        u16(entity+0x7a,disabled);u8(entity+0xa0,gear);u16(entity+0xdc,fuel)
        # The battle command table ([800c3eac]+slot*40h+1ch..3ah, 800802c0) holds random words: the modal reads +7ah, not it.
        table=[rng.choice((0,0,1,rng.randrange(0x10000))) for _ in range(16)];cpu.mem_write((STATE+slot*64+0x1c)&0x1fffffff,struct.pack('<16H',*table))
        records=[]
        for option in range(4):
            descriptor=rng.choice((0x4000,0x1000,0x1001,0x0001,0x2000));cost=rng.choice((0,60,600,1000,1800,3000,rng.randrange(0x10000)))
            at=RECORDS+slot*0x690+(37+option)*40;u16(at,descriptor);u16(at+0x24,cost);records.append([descriptor,cost])
        inputs=[rng.choice((0,0,1,1,3,3,4,4,2,6)) for _ in range(rng.randrange(1,24))]
        inputs.append(rng.choice((4,5)));inputs.extend((4,4,4,5))
        answers=[rng.randrange(2) for _ in range(8)]
        session.update(inputs=list(inputs),answers=list(answers),frames=0,events=[],exhausted=False,list=None)
        cpu.reg_write(UC_MIPS_REG_A0,slot);cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,STOP)
        cpu.emu_start(0x8008cfb8,STOP,count=2000000)
        assert not session['exhausted'] and cpu.reg_read(UC_MIPS_REG_PC)==STOP,'8008cfb8 did not return within the script'
        cases.append(dict(slot=slot,learned=learned,disabled=disabled,gear=gear,fuel=fuel,records=records,inputs=inputs[:session['frames']],answers=answers,
            result=cpu.reg_read(UC_MIPS_REG_V0)&255,option_state=r8(STATE+0x2e6),fuel_after=r16(entity+0xdc),executing=r8(WORK2+0xc6),listed=session['list'],events=session['events']))
    # 80097d5c tail (80098300..800983b4): option 0's fuel when the Gear has special options (+4fh), unless Gear 12h.
    costs=[]
    for number in range(400):
        cpu.mem_write(0,bytes(0x200000));cpu.mem_write(0x8006faf0&0x1fffffff,overlay)
        record=0x80150000;pilot=0x80151000;base=ENTITY;slot=number%3
        maximum=rng.choice((0,9,10,1800,2500,3000,9999,65535,100000,rng.randrange(1<<32)));options=rng.choice((0,1,3,5,7,9,10,25,rng.randrange(256)));gear=rng.choice((0,3,0x12,rng.randrange(256)))
        u32(0x800d2d6c,record);u32(0x800c3e00,pilot);u32(0x800c34b0,base);u8(record+0x4f,options);u32(record+0x64,maximum);u8(pilot+0xa0,gear)
        sentinel=0xbeef;u16(base+0x2814+slot*0x690,sentinel)
        cpu.reg_write(UC_MIPS_REG_T1,slot*8);cpu.reg_write(UC_MIPS_REG_T2,slot);cpu.reg_write(UC_MIPS_REG_T3,0x80152000)
        cpu.emu_start(0x800982f4,0x800983b4,count=1000)
        written=r16(base+0x2814+slot*0x690);assert base+0x2814==RECORDS+37*40+0x24
        costs.append(dict(max_hp=maximum,special_options=options,gear=gear,cost=None if written==sentinel else written))
    # 8009e278 (Gear kind 3): result 2, amount = special options * maximum HP / 10 for the recipient.
    repairs=[]
    for number in range(400):
        cpu.mem_write(0,bytes(0x200000));cpu.mem_write(0x8006faf0&0x1fffffff,overlay)
        target=0x80150000;base=ENTITY;slot=rng.randrange(11)
        maximum=rng.choice((0,1800,3000,9999,rng.randrange(1<<32)));options=rng.choice((0,1,9,rng.randrange(256)))
        u32(0x800d2dc8,target);u32(0x800c34b0,base);u8(0x800c3e50,slot);u8(target+0x4f,options);u32(target+0x64,maximum)
        cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,STOP);cpu.emu_start(0x8009e278,STOP,count=1000)
        repairs.append(dict(max_hp=maximum,special_options=options,type=r8(base+0x5fa0+slot),amount=struct.unpack('<I',cpu.mem_read((base+0x5f6c+slot*4)&0x1fffffff,4))[0]))
    fixture=dict(disable=list(struct.unpack('<4H',bytes(cpu.mem_read(0x800c324e&0x1fffffff,6))+bytes(cpu.mem_read(0x800c323a&0x1fffffff,2)))),cases=cases,costs=costs,repairs=repairs)
    if dump:Path(dump).write_text(json.dumps(fixture));print('dumped',dump);return
    with tempfile.TemporaryDirectory(prefix='xeno-gear-special-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--gear-special-option-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=900)
        assert result.returncode==0 and 'XENO_NATIVE_GEAR_SPECIAL_OPTIONS_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(''.join(line+'\n' for line in result.stdout.splitlines() if line.startswith('XENO_NATIVE_GEAR_SPECIAL_OPTIONS_PASS')),end='')
    queued=sum(1 for case in cases if case['result']==1)
    print(f'XENO_RETAIL_GEAR_SPECIAL_OPTIONS_PASS cases={len(cases)} queued={queued} refused={sum(1 for case in cases for event in case["events"] if event[0]=="sound")} costs={len(costs)} repairs={len(repairs)} source=8008cfb8,8008cde4,80097d5c,8009e278')


if __name__=='__main__':main()
