"""Compare the native debug items (33 Debug Item, 34 Debug Skill) with the owned US menu program.

Runs the item effect 801e31c0 for both items, with 801e3510 and its two routines
801e5058 (fill every inventory bank) and 801e5178 (rewrite the ability records
and the recruited mask) running inside it, on random save blocks, comparing all
typed state they reach; then the whole Items screen 801dbe54 on scripted input
with the debug items in bank 0 (the fill rewrites the very stack being used
before its unit is spent). Only presentation callees are stubbed and the pad
read 801c7bf4 is replaced by the script.
"""
import json
import os
from pathlib import Path
import random
import struct
import subprocess
import sys
import tempfile
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
sys.path.insert(0,str(Path(__file__).resolve().parent))
from asset_pipeline.main_menu import MainMenuImporter
from asset_pipeline.rig_assets import RigAssetImporter
from asset_pipeline.xenogears_disc import XenogearsDisc,unpack
from unicorn import UC_HOOK_CODE
from unicorn.mips_const import UC_MIPS_REG_A0,UC_MIPS_REG_A1,UC_MIPS_REG_A2
from validate_field_items import machine,call,record,fields,FIELDS,P,SAVE,WORK,S330,S33C

BANKS=((0,0x2026,0x1f90,150),(1,0x1d9c,0x1d38,100),(2,0x1ec8,0x1e00,200),(3,0x2120,0x20bc,100),(4,0x221a,0x2184,150))
ABILITY=lambda character:0x16c0+character*0x20
WORDS=dict(Abilities0=0,Abilities1=2,Abilities2=4,Abilities3=6,GearCommandFlags=0x1a)
def typed(save):
    return dict(banks=[[list(save[ids:ids+count]),list(save[quantities:quantities+count])] for _,ids,quantities,count in BANKS],
                abilities=[dict(**{name:struct.unpack_from('<H',save,ABILITY(character)+offset)[0] for name,offset in WORDS.items()},ApPerTurn=save[ABILITY(character)+0x17]) for character in range(11)],
                recruited=struct.unpack_from('<H',save,0x1d30)[0],characters=[fields(save[0x26c+character*0xa4:0x26c+character*0xa4+0xa4]) for character in range(11)])
def untyped_same(before,after):
    """Nothing outside the banks, the ability words, AP per turn, the recruited mask and the record fields may change."""
    expected=bytearray(before)
    for _,ids,quantities,count in BANKS:expected[ids:ids+count]=after[ids:ids+count];expected[quantities:quantities+count]=after[quantities:quantities+count]
    for character in range(11):
        for offset in list(WORDS.values()):expected[ABILITY(character)+offset:ABILITY(character)+offset+2]=after[ABILITY(character)+offset:ABILITY(character)+offset+2]
        expected[ABILITY(character)+0x17]=after[ABILITY(character)+0x17]
        for offset,encoding in FIELDS.values():expected[0x26c+character*0xa4+offset:0x26c+character*0xa4+offset+struct.calcsize(encoding)]=after[0x26c+character*0xa4+offset:0x26c+character*0xa4+offset+struct.calcsize(encoding)]
    expected[0x1d30:0x1d32]=after[0x1d30:0x1d32]
    return bytes(expected)==bytes(after)

def main():
    root=Path(__file__).resolve().parents[1]
    with XenogearsDisc(sys.argv[1] if len(sys.argv)>1 and not sys.argv[1].startswith('--') else '/home/virant/dev/wol/xeno/disc1.bin') as disc:
        overlay=disc.file(disc.dirs[16]+3);items=unpack(RigAssetImporter.parts(disc.file(disc.dirs[16]))[0]);catalog=MainMenuImporter(disc).export_catalog()
    generator=random.Random(0x44454247)
    def dress(save):
        for _,ids,quantities,count in BANKS:
            for slot in range(count):
                if generator.random()<0.5:save[ids+slot]=generator.randrange(1,150);save[quantities+slot]=generator.randrange(1,100)
        for character in range(11):
            for offset in WORDS.values():struct.pack_into('<H',save,ABILITY(character)+offset,generator.randrange(65536))
            save[ABILITY(character)+0x17]=generator.randrange(256)
            maximum=generator.randrange(1,1000);ether=generator.randrange(100)
            save[0x26c+character*0xa4:0x26c+character*0xa4+0xa4]=record(dict(Hp=generator.randrange(maximum+1),MaxHp=maximum,Ep=generator.randrange(ether+1),MaxEp=ether,**{name:generator.randrange(256) for name in ('Attack','Defence','Ether','EtherDefence','WeightExtra')}),generator)
        struct.pack_into('<H',save,0x1d30,generator.choice((generator.randrange(0x1000),0x800|generator.randrange(0x800),1)))
    effects=[];cpu=machine(overlay,items,{0x801e5058,0x801e5178},[(0x801e31c0,0x801e35b8)])
    for trial in range(200):
        item=33+trial%2;character=generator.randrange(11);save=bytearray(0x2400);dress(save)
        cpu.mem_write(P(SAVE),bytes(save));refused=call(cpu,0x801e31c0,S330,character,item);after=bytes(cpu.mem_read(P(SAVE),0x2400))
        assert untyped_same(save,after) and not refused,trial
        effects.append(dict(item=item,character=character,before=typed(save),after=typed(after)))
    # 801dbe54 with the debug items in stock.
    real={0x801dbe54,0x801dbdb4,0x801dbd4c,0x801db920,0x801da5bc,0x801c865c,0x801e31c0,0x801d9704,0x801e5058,0x801e5178}
    ranges=[(0x801dbe54,0x801dc1d4),(0x801db920,0x801dbd4c),(0x801da5bc,0x801da9a8),(0x801e31c0,0x801e35b8),(0x801e5058,0x801e5300)]
    sessions=[]
    for trial in range(60):
        save=bytearray(0x2400);dress(save)
        for slot in generator.sample(range(20),3):save[0x2026+slot]=generator.choice((33,34));save[0x1f90+slot]=generator.choice((1,2,9,10,11))
        party=generator.sample(range(11),generator.choice((1,2,3)))
        # The menu lists recruited members only.
        struct.pack_into('<H',save,0x1d30,struct.unpack_from('<H',save,0x1d30)[0]|sum(1<<character for character in party));party+=[0xff]*(3-len(party))
        inputs=[]
        while len(inputs)<generator.randrange(20,160):
            inputs+=generator.choice(([4,4,4,4,8,8],[0],[1],[2],[3],[4],[5],[9],[10],[8]))
        cpu=machine(overlay,items,real,ranges);cpu.mem_write(P(SAVE),bytes(save));cpu.mem_write(P(S33C+0x30),bytes(party));cpu.mem_write(P(WORK+0x4dc),bytes((0,)));cpu.mem_write(P(0x80059171),bytes((0,)))
        feed=list(inputs);log=[];sounds=[]
        def hook(emulator,address,size,_,feed=feed,log=log,sounds=sounds):
            if address==0x801c7bf4:emulator.mem_write(P(WORK+0x325),bytes((feed.pop(0) if feed else 5,)))
            elif address==0x801db0a8 and emulator.reg_read(UC_MIPS_REG_A2)==0:log.append([emulator.reg_read(UC_MIPS_REG_A0),emulator.reg_read(UC_MIPS_REG_A1)])
            elif address==0x801c8574:sounds.append(emulator.reg_read(UC_MIPS_REG_A0))
        for address in (0x801c7bf4,0x801db0a8,0x801c8574):cpu.hook_add(UC_HOOK_CODE,hook,begin=address,end=address)
        call(cpu,0x801dbe54);after=bytes(cpu.mem_read(P(SAVE),0x2400));assert untyped_same(save,after),trial
        sessions.append(dict(party=party,inputs=inputs,before=typed(save),after=typed(after),log=log,sounds=sounds,unread=len(feed)))
    assert sum(session['sounds'].count(0x37) for session in sessions)>30 and any(session['before']['abilities']!=session['after']['abilities'] for session in sessions)
    with tempfile.TemporaryDirectory(prefix='xeno-debug-items-') as temporary:
        path=Path(temporary)/'cases.json';path.write_text(json.dumps(dict(catalog=catalog,effects=effects,sessions=sessions)))
        # Without tiering the suite's allocation-free contracts that run after these cases do not see JIT promotion.
        result=subprocess.run(['dotnet','run','--project','tests/domain/XenoDomainContracts.csproj','--','--debug-item-cases='+str(path)],cwd=root,capture_output=True,text=True,timeout=600,env=dict(os.environ,DOTNET_TieredCompilation='0'))
        assert result.returncode==0 and 'XENO_NATIVE_DEBUG_ITEMS_PASS' in result.stdout,result.stdout[-3000:]+result.stderr[-3000:]
        print(next(line for line in result.stdout.splitlines() if 'XENO_NATIVE_DEBUG_ITEMS_PASS' in line))
    print(f'XENO_RETAIL_DEBUG_ITEMS_PASS effects={len(effects)} sessions={len(sessions)} uses={sum(session["sounds"].count(0x37) for session in sessions)} effect=801e31c0 debug=801e3510 fill=801e5058 learn=801e5178 screen=801dbe54')

if __name__=='__main__':
    main()
