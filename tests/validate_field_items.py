"""Compare the native Items screen and field item effects with the owned US menu program.

Runs the original effect routine 801e31c0 for every item id on crafted character
records, and the whole Items screen 801dbe54 (scroll limit 801dbdb4, list
normalisation 801da5bc, swap 801dbd4c, use 801db920, target step 801d9704)
on scripted input codes. Only presentation callees are stubbed and the pad read
801c7bf4 is replaced by the script. The two debug items are left out here:
tests/validate_debug_items.py compares them with all the state they reach.
"""
import json
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from asset_pipeline.main_menu import MainMenuImporter
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from unicorn import UC_HOOK_CODE,Uc,UC_ARCH_MIPS,UC_MODE_MIPS32,UC_MODE_LITTLE_ENDIAN
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3,UC_MIPS_REG_SP,UC_MIPS_REG_RA,UC_MIPS_REG_PC,UC_MIPS_REG_V0

BASE,SAVE=0x801c5000,0x8006d634
WORK,S330,TABLE,S33C,S428,S42C,HEAP=0x80180000,0x80190000,0x80191000,0x80192000,0x80193000,0x80194000,0x80198000
FIELDS=dict(Hp=(0x4c,'H'),MaxHp=(0x4e,'H'),Ep=(0x50,'H'),MaxEp=(0x52,'H'),Attack=(0x58,'B'),Defence=(0x59,'B'),Ether=(0x5b,'B'),EtherDefence=(0x5c,'B'),WeightExtra=(0x78,'B'))
STUB=struct.pack('<2I',0x03e00008,0x00001021)
ALLOC=struct.pack('<3I',0x3c020000|(HEAP>>16),0x03e00008,0x34420000|(HEAP&0xffff))
P=lambda address:address&0x1fffffff

def machine(overlay,items,real,ranges):
    cpu=Uc(UC_ARCH_MIPS,UC_MODE_MIPS32|UC_MODE_LITTLE_ENDIAN);cpu.mem_map(0,0x200000);cpu.mem_write(P(BASE),overlay)
    for low,high in ranges:
        for address in range(low,high,4):
            word=struct.unpack_from('<I',overlay,address-BASE)[0]
            if word>>26!=3:continue
            target=(word&0x3ffffff)<<2|0x80000000
            if target not in real:cpu.mem_write(P(target),ALLOC if target==0x80031bdc else STUB)
    cpu.mem_write(P(0x800625a0),struct.pack('<I',WORK))
    for offset,pointer in ((0x330,S330),(0x33c,S33C),(0x428,S428),(0x42c,S42C)):cpu.mem_write(P(WORK+offset),struct.pack('<I',pointer))
    cpu.mem_write(P(S330+0x1c),struct.pack('<I',TABLE));cpu.mem_write(P(TABLE),items)
    return cpu

def call(cpu,function,*arguments,count=20000000):
    for register,value in zip((UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2,UC_MIPS_REG_A3),arguments):cpu.reg_write(register,value)
    cpu.reg_write(UC_MIPS_REG_SP,0x801fe000);cpu.reg_write(UC_MIPS_REG_RA,0x801ff000)
    cpu.emu_start(function,0x801ff000,count=count);assert cpu.reg_read(UC_MIPS_REG_PC)==0x801ff000
    return cpu.reg_read(UC_MIPS_REG_V0)

def record(state,generator):
    raw=bytearray(generator.randbytes(0xa4))
    for name,(offset,encoding) in FIELDS.items():struct.pack_into('<'+encoding,raw,offset,state[name])
    return bytes(raw)
def fields(raw):return {name:struct.unpack_from('<'+encoding,raw,offset)[0] for name,(offset,encoding) in FIELDS.items()}

def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin') as disc:
        overlay=disc.file(disc.dirs[16]+3);items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]))[0]);catalog=MainMenuImporter(disc).export_catalog()
    generator=random.Random(0x4954454d)
    def states():
        yield dict(Hp=100,MaxHp=500,Ep=10,MaxEp=50,Attack=20,Defence=30,Ether=40,EtherDefence=50,WeightExtra=3)
        yield dict(Hp=500,MaxHp=500,Ep=10,MaxEp=50,Attack=199,Defence=200,Ether=198,EtherDefence=200,WeightExtra=0)
        yield dict(Hp=100,MaxHp=500,Ep=50,MaxEp=50,Attack=200,Defence=1,Ether=200,EtherDefence=1,WeightExtra=199)
        yield dict(Hp=500,MaxHp=500,Ep=50,MaxEp=50,Attack=0,Defence=0,Ether=0,EtherDefence=0,WeightExtra=200)
        yield dict(Hp=0,MaxHp=999,Ep=0,MaxEp=99,Attack=255,Defence=255,Ether=255,EtherDefence=255,WeightExtra=255)
        yield dict(Hp=451,MaxHp=980,Ep=41,MaxEp=95,Attack=1,Defence=1,Ether=1,EtherDefence=1,WeightExtra=1)
        yield dict(Hp=600,MaxHp=500,Ep=60,MaxEp=50,Attack=1,Defence=1,Ether=1,EtherDefence=1,WeightExtra=2)
        for _ in range(12):
            maximum=generator.randrange(1,1000);ether=generator.randrange(100)
            yield dict(Hp=generator.randrange(maximum+1),MaxHp=maximum,Ep=generator.randrange(ether+1),MaxEp=ether,**{name:generator.randrange(256) for name in ('Attack','Defence','Ether','EtherDefence','WeightExtra')})

    # 801e31c0(work+0x330 block, character, item).
    effects=[];cpu=machine(overlay,items,{0x801e5058,0x801e5178},[(0x801e31c0,0x801e35b8)])
    for item in range(150):
        if item in (33,34):continue
        for character in (0,10):
            for state in states():
                cpu.mem_write(P(SAVE),bytes(0x2400));raw=record(state,generator);cpu.mem_write(P(SAVE+0x26c+character*0xa4),raw)
                before=bytes(cpu.mem_read(P(SAVE),0x2400));refused=call(cpu,0x801e31c0,S330,character,item);after=bytearray(cpu.mem_read(P(SAVE),0x2400))
                result=fields(after[0x26c+character*0xa4:0x26c+character*0xa4+0xa4])
                # Nothing but the nine typed fields of that record may change.
                for name,(offset,encoding) in FIELDS.items():struct.pack_into('<'+encoding,after,0x26c+character*0xa4+offset,state[name])
                assert bytes(after)==before,(item,state)
                effects.append(dict(item=item,before=state,after=result,refused=refused!=0))

    # 801dbe54: the whole screen.
    real={0x801dbe54,0x801dbdb4,0x801dbd4c,0x801db920,0x801da5bc,0x801c865c,0x801e31c0,0x801d9704,0x801e5058,0x801e5178}
    ranges=[(0x801dbe54,0x801dc1d4),(0x801db920,0x801dbd4c),(0x801da5bc,0x801da9a8),(0x801e31c0,0x801e35b8)]
    usable=[item for item in range(1,150) if items[item*16+6]&0x80 and item not in (33,34)];others=[item for item in range(1,150) if item not in (33,34)]
    sessions=[]
    for trial in range(int(next((argument[9:] for argument in sys.argv if argument.startswith('--trials=')),120))):
        save=bytearray(0x2400);count=generator.choice((3,10,17,18,40,149,150))
        for slot in range(count):
            if generator.random()<0.75:save[0x2026+slot]=generator.choice(usable) if generator.random()<0.6 else generator.choice(others);save[0x1f90+slot]=generator.choice((0,1,1,2,5,99,100,200))
            elif generator.random()<0.3:save[0x1f90+slot]=generator.randrange(1,5)
        save[0x2026+count-1]=generator.choice(usable);save[0x1f90+count-1]=2
        party=generator.sample(range(11),3);party[generator.choice((1,2,3,3)):]=[];party+=[0xff]*(3-len(party))
        characters=[]
        for character in range(11):
            state=next(iter([dict(Hp=0,MaxHp=1,Ep=0,MaxEp=0,Attack=0,Defence=0,Ether=0,EtherDefence=0,WeightExtra=0)]))
            maximum=generator.randrange(1,1000);ether=generator.randrange(100)
            state.update(Hp=generator.choice((maximum,generator.randrange(maximum+1))),MaxHp=maximum,Ep=generator.choice((ether,generator.randrange(ether+1))),MaxEp=ether,**{name:generator.randrange(256) for name in ('Attack','Defence','Ether','EtherDefence','WeightExtra')})
            characters.append(state);save[0x26c+character*0xa4:0x26c+character*0xa4+0xa4]=record(state,generator)
        member=0;mode=generator.choice((0,1))
        inputs=[generator.choice((0,1,1,1,2,3,4,4,4,4,5,6,7,8,9,10,12)) for _ in range(generator.randrange(20,300))]
        cpu=machine(overlay,items,real,ranges);cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(S33C+0x30),bytes(party));cpu.mem_write(P(WORK+0x4dc),bytes((member,)));cpu.mem_write(P(0x80059171),bytes((mode,)))
        feed=list(inputs);log=[];sounds=[]
        def hook(emulator,address,size,_,feed=feed,log=log,sounds=sounds):
            if address==0x801c7bf4:emulator.mem_write(P(WORK+0x325),bytes((feed.pop(0) if feed else 5,)))
            elif address==0x801db0a8 and emulator.reg_read(UC_MIPS_REG_A2)==0:log.append([emulator.reg_read(UC_MIPS_REG_A0),emulator.reg_read(UC_MIPS_REG_A1)])
            elif address==0x801c8574:sounds.append(emulator.reg_read(UC_MIPS_REG_A0))
        for address in (0x801c7bf4,0x801db0a8,0x801c8574):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        call(cpu,0x801dbe54);after=bytes(cpu.mem_read(P(SAVE),0x2400))
        changed=bytearray(after)
        for character in range(11):
            for name,(offset,encoding) in FIELDS.items():struct.pack_into('<'+encoding,changed,0x26c+character*0xa4+offset,characters[character][name])
        changed[0x1f90:0x1f90+150]=save[0x1f90:0x1f90+150];changed[0x2026:0x2026+150]=save[0x2026:0x2026+150]
        assert bytes(changed)==bytes(save),trial
        sessions.append(dict(ids=list(save[0x2026:0x2026+150]),quantities=list(save[0x1f90:0x1f90+150]),party=party,characters=characters,member=member,mode=mode,inputs=inputs,
                             log=log,sounds=sounds,unread=len(feed),final_ids=list(after[0x2026:0x2026+150]),final_quantities=list(after[0x1f90:0x1f90+150]),
                             final_characters=[fields(after[0x26c+character*0xa4:0x26c+character*0xa4+0xa4]) for character in range(11)]))
    assert any(0x37 in session['sounds'] for session in sessions) and any(4 in session['sounds'] for session in sessions)

    fixture=dict(catalog=catalog,effects=effects,sessions=sessions)
    export=next((argument[9:] for argument in sys.argv if argument.startswith('--export=')),None)
    if export:
        Path(export).write_text(json.dumps(fixture));print(f'XENO_FIELD_ITEMS_EXPORTED effects={len(effects)} sessions={len(sessions)}');return
    with tempfile.TemporaryDirectory(prefix='xeno-field-items-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(fixture))
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--field-item-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=300)
        assert result.returncode==0 and 'XENO_NATIVE_FIELD_ITEMS_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_FIELD_ITEMS_PASS' in line))
    print(f'XENO_RETAIL_FIELD_ITEMS_PASS effects={len(effects)} items=148 sessions={len(sessions)} frames={sum(len(session["log"]) for session in sessions)} uses={sum(session["sounds"].count(0x37) for session in sessions)} refusals={sum(session["sounds"].count(4) for session in sessions)}')

if __name__=='__main__':
    main()
