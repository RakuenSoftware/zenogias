# SPDX-License-Identifier: AGPL-3.0-only
"""Compare the native main menu's request and top-level rules with the owned US code (the C# side reads its catalogue
from the disc: --disc-image).

Runs the original field loop's menu-button test (80078a40), its dispatch test
(800789b8), the body-variant routine (800798bc), the menu program's party
listing (801c6aa0), its entry loop (801c55a0 with the dispatcher 801c531c) and
the cursor store of its exit (801c5fe4). Only presentation calls, the pad read
and the entered screens are removed; every test and arithmetic step is retail.
"""
import itertools
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from oracle.xenogears_disc import XenogearsDisc,unpack
from unicorn import UC_HOOK_CODE,Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_S1,UC_MIPS_REG_S3

FIELD_BASE,MENU_BASE,SAVE,STOP=0x8006faf0,0x801c5000,0x8006d634,0x801ff000
WORK,PARTY,DRAW,TEXT,CARD,ACTORS,ENTITY=0x80100000,0x80110000,0x80120000,0x80130000,0x80140000,0x80150000,0x80158000

def machine(executable,field,menu):
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000)
    load=struct.unpack_from('<I',executable,24)[0];cpu.mem_write(load&0x1fffff,executable[2048:])
    cpu.mem_write(FIELD_BASE&0x1fffff,field);cpu.mem_write(MENU_BASE&0x1fffff,menu)
    return cpu

def run(cpu,start,stops,limit=200000):
    cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,STOP)
    hit=[]
    def stop(uc,address,size,data):
        if address in stops:hit.append(address);uc.emu_stop()
    hook=cpu.hook_add(UC_HOOK_CODE,stop)
    try:cpu.emu_start(start,STOP,count=limit)
    finally:cpu.hook_del(hook)
    return hit[0] if hit else cpu.reg_read(UC_MIPS_REG_PC)

def poke(cpu,address,encoding,value):cpu.mem_write(address&0x1fffff,struct.pack('<'+encoding,value))
def peek(cpu,address,encoding):return struct.unpack('<'+encoding,bytes(cpu.mem_read(address&0x1fffff,struct.calcsize(encoding))))[0]

def nop_calls(cpu,image,base,start,end,keep=()):
    """Remove jal instructions in [start,end) except those to `keep`."""
    for address in range(start,end,4):
        word=struct.unpack_from('<I',image,address-base)[0]
        if word>>26==3 and ((word&0x3ffffff)<<2|0x80000000) not in keep:cpu.mem_write(address&0x1fffff,bytes(4))

def main():
    root=Path(__file__).resolve().parents[1]
    disc_path=str(next((argument for argument in sys.argv[1:] if not argument.startswith('--')),None) or (root.parent.parent/'xeno'/'disc1.bin' if not (root/'disc1.bin').exists() else root/'disc1.bin'))
    with XenogearsDisc(disc_path) as disc:
        executable=disc.executable();field=unpack(disc.file(36));menu=disc.file(disc.dirs[16]+3);image=disc_path
    generator=random.Random(0x58454e4f)

    # 80078a40..80078aac: the menu button's request.
    gates=[]
    for pressed,disabled,request,control,mode in itertools.product((0,0x10,0x20,0x110,0xffef),(0,1),(0xff,0x80,1),(0,1),(0,1,5)):
        cpu=machine(executable,field,menu)
        poke(cpu,0x800c3900,'H',pressed);poke(cpu,0x800b21d0,'B',disabled);poke(cpu,0x800adb64,'I',request);poke(cpu,0x800adb68,'I',control);poke(cpu,0x800b236c,'H',mode)
        cpu.reg_write(UC_MIPS_REG_S1,1);cpu.reg_write(UC_MIPS_REG_S3,0xff)
        assert run(cpu,0x80078a40,{0x80078aac})==0x80078aac
        after=peek(cpu,0x800adb64,'I')
        gates.append(dict(pressed=pressed,disabled=disabled,pending=request!=0xff,control=control,mode=mode,requested=request==0xff and after==0x80,parameter=peek(cpu,0x80059171,'B')))
    assert sum(case['requested'] for case in gates)==6

    # 8009f5f4 (opcode a7): the controlled body's update owns the frame (800adb68 = 1 at 8009f694) or stores "no direction" (8009f9a8).
    ownerships=[]
    for flags,slots,lock in itertools.product((0x4000,0),((1,1,1,1),(0,1,1,1),(1,1,0,1),(1,1,1,0),(0,0,0,0)),(0,-1,1)):
        cpu=machine(executable,field,menu);poke(cpu,0x800b0078,'I',ENTITY);poke(cpu,ENTITY,'I',flags);poke(cpu,0x800b2176,'h',lock);poke(cpu,0x800afe9c,'H',0)
        for slot,value in enumerate(slots):poke(cpu,0x800c2a14+slot*0x498,'h',value)
        end=run(cpu,0x8009f5f4,{0x8009f694,0x8009f9a8,0x8009f9bc});assert end in (0x8009f694,0x8009f9a8,0x8009f9bc)
        ownerships.append(dict(controlled=flags!=0,dialogue=0 in slots,locked=lock!=0,owned=end==0x8009f694,ignored=end==0x8009f9bc))
    assert sum(case['owned'] for case in ownerships)==1

    # 800789b8..: a pending request is served (80078a28) or kept (80078a40).
    dispatches=[]
    for request,buffer,flags in itertools.product((0xff,0x80),(0,1),(0,0x800,0x1000,0x1800,0x4000,0x2000)):
        cpu=machine(executable,field,menu)
        poke(cpu,0x800adb64,'I',request);poke(cpu,0x800adb08,'I',buffer);poke(cpu,0x800b226c,'I',2);poke(cpu,0x800afb10,'I',ACTORS)
        poke(cpu,ACTORS+2*0x5c+0x4c,'I',ENTITY);poke(cpu,ENTITY,'I',flags)
        cpu.reg_write(UC_MIPS_REG_S1,1);cpu.reg_write(UC_MIPS_REG_S3,0xff)
        end=run(cpu,0x800789b8,{0x80078a28,0x80078a40});assert end in (0x80078a28,0x80078a40)
        dispatches.append(dict(pending=request!=0xff,buffer=buffer,flags=flags,served=end==0x80078a28))

    # 800798bc: the on-foot or Gear body variant (80059179): 800b2268 (the field has party Gear graphics, fe 1e) and the
    # controlled actor's (800b226c) script entity (800afb10 + 5ch*actor, +4ch) material word +14h; the override 800b234c.
    variants=[]
    for gears,material,override,actor in itertools.product((0,1,2),(0,0x40,0x80,0xc0,0x38,0x100,0x3f,0x1c0,-1),(0xff,0,1,2,-1),(0,2)):
        cpu=machine(executable,field,menu)
        poke(cpu,0x800b2268,'I',gears);poke(cpu,0x800b226c,'I',actor);poke(cpu,0x800afb10,'I',ACTORS);poke(cpu,ACTORS+actor*0x5c+0x4c,'I',ENTITY)
        poke(cpu,ENTITY+0x14,'i',material);poke(cpu,0x800b234c,'h',override);poke(cpu,0x80059179,'B',0x55)
        assert run(cpu,0x800798bc,set())==STOP
        variants.append(dict(gear_graphics=gears!=0,material=material,override=override,actor=actor,variant=peek(cpu,0x80059179,'B')))
    assert {case['variant'] for case in variants}>={0,1,2}

    def menu_machine():
        cpu=machine(executable,field,menu)
        poke(cpu,0x800625a0,'I',WORK)
        for offset,target in ((0x33c,PARTY),(0x350,DRAW),(0x32c,TEXT),(0x348,CARD)):poke(cpu,WORK+offset,'I',target)
        return cpu

    # 801c6aa0: list the party, count Gears, place the cursor. Its tail call 801c65f4 loads artwork.
    opens=[]
    for index in range(160):
        cpu=menu_machine();nop_calls(cpu,menu,MENU_BASE,0x801c6aa0,0x801c6d48,keep={0x801c865c})
        party=[generator.choice((0xff,0xff)+tuple(range(11))) for _ in range(3)]
        available=generator.choice((0x7ff,0xffff,generator.randrange(0x800),generator.randrange(0x10000)));frame=generator.choice((0xffff,0x7ff,generator.randrange(0x10000)))
        gears=[generator.choice((0xff,0xff,generator.randrange(20))) for _ in range(11)]
        mode=generator.choice((0,0,2,6));parameter=generator.choice((0,0,1,5));remembered=generator.randrange(7)
        poke(cpu,0x80059460,'B',mode);poke(cpu,0x80059171,'B',parameter);poke(cpu,0x800594cc,'B',remembered)
        poke(cpu,SAVE+0x1d30,'H',available);poke(cpu,SAVE+0x1d32,'H',frame)
        for slot,member in enumerate(party):poke(cpu,SAVE+0x1d34+slot,'B',member)
        for member,gear in enumerate(gears):poke(cpu,SAVE+0x26c+member*0xa4+0xa0,'B',gear)
        poke(cpu,WORK+0x4dc,'B',0xee)
        assert run(cpu,0x801c6aa0,set())==STOP
        opens.append(dict(party=party,available=available,frame=frame,gears=gears,mode=mode,parameter=parameter,remembered=remembered,
                          cursor=peek(cpu,WORK+0x336,'B'),listed=[peek(cpu,PARTY+0x30+slot,'B') for slot in range(3)],has_gear=[peek(cpu,PARTY+0x60+slot,'B') for slot in range(3)],
                          members=peek(cpu,WORK+0x32b,'B'),gear_members=peek(cpu,WORK+0x33b,'B'),member=peek(cpu,WORK+0x4dc,'B')))

    # 801c55a0: the entry loop. The pad read (801c7bf4) is replaced by the case's input codes.
    loops=[]
    for index in range(120):
        cpu=menu_machine()
        nop_calls(cpu,menu,MENU_BASE,0x801c531c,0x801c5fe4,keep={0x801c531c});nop_calls(cpu,menu,MENU_BASE,0x801c5fe4,0x801c6080)
        codes=[generator.choice((1,1,3,3,4,0,2,8)) for _ in range(generator.randrange(2,16))]+[generator.choice((5,5,4))]
        cursor=generator.randrange(7);gear_members=generator.choice((0,0,1,3));parameter=generator.choice((0,0,1))
        poke(cpu,WORK+0x336,'B',cursor);poke(cpu,WORK+0x337,'B',0xff);poke(cpu,WORK+0x33b,'B',gear_members)
        poke(cpu,0x80059460,'B',0);poke(cpu,0x80059171,'B',parameter);poke(cpu,0x800594cc,'B',0x77)
        steps=[];feed=iter(codes)
        def trace(uc,address,size,data,steps=steps,feed=feed,cpu=cpu):
            if address==0x801c55c4:
                code=next(feed,None)
                if code is None:code=5
                if steps:steps[-1]['cursor']=peek(cpu,WORK+0x336,'B')
                poke(cpu,WORK+0x325,'B',code);steps.append(dict(code=code,buzz=False,entered=-1))
            elif address==0x801c5638:steps[-1]['buzz']=True
            elif address==0x801c5680:steps[-1]['entered']=peek(cpu,WORK+0x336,'B')
        hook=cpu.hook_add(UC_HOOK_CODE,trace,begin=0x801c55a0,end=0x801c57a0)
        assert run(cpu,0x801c55a0,set())==STOP
        cpu.hook_del(hook);steps[-1]['cursor']=peek(cpu,WORK+0x336,'B')
        # 801c5fe4: mode 0 stores the cursor unless the parameter byte is set.
        assert run(cpu,0x801c5fe4,{0x801c6080})==0x801c6080
        loops.append(dict(start=cursor,gear_members=gear_members,parameter=parameter,steps=steps,remembered=peek(cpu,0x800594cc,'B')))
    assert any(step['buzz'] for case in loops for step in case['steps']) and any(case['remembered']==0x77 for case in loops)

    # 801e2be4: the Status loop. Its options, drawing and resource loading are removed; member stepping (801d9704) is real.
    statuses=[]
    for index in range(80):
        cpu=menu_machine();nop_calls(cpu,menu,MENU_BASE,0x801e2be4,0x801e3088,keep={0x801d9704})
        party=generator.sample(range(11),3);party[generator.choice((1,2,3,3)):]=[];party+=[0xff]*(3-len(party))
        for slot,member in enumerate(party):poke(cpu,PARTY+0x30+slot,'B',member)
        poke(cpu,WORK+0x4dc,'B',generator.randrange(3));poke(cpu,WORK+0x33a,'B',3)
        codes=[generator.choice((1,1,3,3,9,9,10,4,8,0,2,6)) for _ in range(generator.randrange(2,24))]
        steps=[];feed=iter(codes)
        def trace(uc,address,size,data,steps=steps,feed=feed,cpu=cpu):
            if address==0x801e2c90:
                code=next(feed,5);state=dict(member=uc.reg_read(UC_MIPS_REG_S1)&0xff,cursor=peek(cpu,WORK+0x338,'B'))
                if steps:steps[-1].update(after=state)
                poke(cpu,WORK+0x325,'B',code);steps.append(dict(code=code,before=state,shown=False,entered=-1))
            elif address==0x801e2cb8:steps[-1]['shown']=True
            elif address in (0x801e2e54,0x801e2eb0,0x801e2ec8):steps[-1]['entered']={0x801e2e54:0,0x801e2eb0:1,0x801e2ec8:2}[address]
        hook=cpu.hook_add(UC_HOOK_CODE,trace,begin=0x801e2be4,end=0x801e3088)
        assert run(cpu,0x801e2be4,set())==STOP;cpu.hook_del(hook)
        statuses.append(dict(party=party,steps=steps))
    assert any(step['entered']==2 for case in statuses for step in case['steps'])

    fixture=dict(ownerships=ownerships,statuses=statuses,gates=gates,dispatches=dispatches,variants=variants,opens=opens,loops=loops)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_MAIN_MENU_EXPORTED gates={len(gates)} opens={len(opens)} loops={len(loops)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-main-menu-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--main-menu-cases='+str(path),'--disc-image='+image],cwd=root,capture_output=True,text=True,timeout=300)
        assert result.returncode==0 and 'XENO_NATIVE_MAIN_MENU_PASS' in result.stdout,result.stdout+result.stderr
        print(result.stdout,end='')
    print(f'XENO_RETAIL_MAIN_MENU_PASS gates={len(gates)} dispatches={len(dispatches)} variants={len(variants)} opens={len(opens)} loops={len(loops)} status_sessions={len(statuses)} steps={sum(len(case["steps"]) for case in loops)}')

if __name__=='__main__':
    main()
